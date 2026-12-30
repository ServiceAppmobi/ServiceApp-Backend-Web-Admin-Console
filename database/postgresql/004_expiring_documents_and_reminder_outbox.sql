-- Expiring-document register and durable reminder outbox.
-- Apply only to the dedicated Portal PostgreSQL database after review.
-- Never apply to the mobile RDS database.
CREATE TABLE IF NOT EXISTS portal.expiring_documents
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    community_crm_id uuid NOT NULL,
    category varchar(24) NOT NULL,
    title varchar(240) NOT NULL,
    country_code char(2) NOT NULL,
    issuer varchar(200),
    reference_number varchar(120),
    issued_on date,
    expires_on date NOT NULL,
    sharepoint_drive_item_id varchar(300),
    sharepoint_web_url text,
    timezone_id varchar(80) NOT NULL,
    status varchar(20) NOT NULL DEFAULT 'active',
    reminder_offsets_days integer[] NOT NULL DEFAULT ARRAY[90,60,30,7,1,0],
    created_by_subject varchar(200) NOT NULL,
    updated_by_subject varchar(200) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    archived_at timestamptz,
    CONSTRAINT uq_expiring_documents_tenant_id UNIQUE (tenant_id, id),
    CONSTRAINT ck_expiring_documents_category CHECK
        (category IN ('contract','avcb','clcb','lgpd','rodo','license','other')),
    CONSTRAINT ck_expiring_documents_status CHECK
        (status IN ('active','archived','replaced')),
    CONSTRAINT ck_expiring_documents_country CHECK (country_code ~ '^[A-Z]{2}$'),
    CONSTRAINT ck_expiring_documents_offsets CHECK
        (cardinality(reminder_offsets_days) BETWEEN 1 AND 12
         AND 0 = ALL (SELECT unnest(reminder_offsets_days) WHERE unnest < 0) IS NOT TRUE)
);

CREATE INDEX IF NOT EXISTS ix_expiring_documents_due
    ON portal.expiring_documents (expires_on, tenant_id)
    WHERE status = 'active';
CREATE INDEX IF NOT EXISTS ix_expiring_documents_community
    ON portal.expiring_documents (tenant_id, community_crm_id, expires_on);

CREATE TABLE IF NOT EXISTS portal.document_reminder_outbox
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    document_id uuid NOT NULL,
    days_before_expiry integer NOT NULL,
    channel varchar(12) NOT NULL,
    recipient_subject varchar(200) NOT NULL,
    status varchar(20) NOT NULL DEFAULT 'pending',
    idempotency_key varchar(240) NOT NULL,
    attempt_count integer NOT NULL DEFAULT 0,
    next_attempt_at timestamptz NOT NULL DEFAULT now(),
    provider_message_id varchar(240),
    failure_code varchar(100),
    created_at timestamptz NOT NULL DEFAULT now(),
    accepted_at timestamptz,
    delivered_at timestamptz,
    failed_at timestamptz,
    CONSTRAINT fk_document_reminder_document
        FOREIGN KEY (tenant_id, document_id)
        REFERENCES portal.expiring_documents (tenant_id, id),
    CONSTRAINT uq_document_reminder_occurrence
        UNIQUE (tenant_id, document_id, days_before_expiry, channel),
    CONSTRAINT uq_document_reminder_idempotency UNIQUE (tenant_id, idempotency_key),
    CONSTRAINT ck_document_reminder_channel CHECK (channel IN ('email','sms')),
    CONSTRAINT ck_document_reminder_status CHECK
        (status IN ('pending','processing','accepted','delivered','failed','cancelled')),
    CONSTRAINT ck_document_reminder_offset CHECK (days_before_expiry >= 0),
    CONSTRAINT ck_document_reminder_attempts CHECK (attempt_count >= 0)
);

CREATE INDEX IF NOT EXISTS ix_document_reminder_outbox_dispatch
    ON portal.document_reminder_outbox (next_attempt_at, created_at)
    WHERE status IN ('pending','failed');

CREATE TABLE IF NOT EXISTS portal.document_reminder_audit
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    document_id uuid NOT NULL,
    actor_subject varchar(200) NOT NULL,
    action varchar(40) NOT NULL,
    details jsonb NOT NULL DEFAULT '{}'::jsonb,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT fk_document_reminder_audit_document
        FOREIGN KEY (tenant_id, document_id)
        REFERENCES portal.expiring_documents (tenant_id, id)
);

DO $$
DECLARE table_name text;
BEGIN
    FOREACH table_name IN ARRAY ARRAY[
        'expiring_documents',
        'document_reminder_outbox',
        'document_reminder_audit'
    ]
    LOOP
        EXECUTE format('ALTER TABLE portal.%I ENABLE ROW LEVEL SECURITY', table_name);
        EXECUTE format('ALTER TABLE portal.%I FORCE ROW LEVEL SECURITY', table_name);
        EXECUTE format('DROP POLICY IF EXISTS %I_tenant_isolation ON portal.%I',
                       table_name, table_name);
        EXECUTE format(
            'CREATE POLICY %I_tenant_isolation ON portal.%I
             USING (tenant_id = NULLIF(current_setting(''portal.tenant_id'', true), '''')::uuid)
             WITH CHECK (tenant_id = NULLIF(current_setting(''portal.tenant_id'', true), '''')::uuid)',
            table_name, table_name);
    END LOOP;
END $$;

COMMENT ON TABLE portal.expiring_documents IS
    'Tenant-scoped metadata for legal/contract documents. SharePoint remains the file store; Dynamics remains authoritative for CRM entities.';
COMMENT ON TABLE portal.document_reminder_outbox IS
    'Durable, idempotent reminder dispatch queue. Provider delivery must be performed by an authenticated server worker.';
COMMENT ON TABLE portal.document_reminder_audit IS
    'Tenant-scoped audit trail for document register and reminder actions.';

-- Runtime must use a dedicated non-owner role without BYPASSRLS.
-- Set portal.tenant_id transaction-locally only after server-side membership verification.
-- No browser-supplied tenant ID may be used as authorization.

-- Manager notification inbox and unified To do board.
-- Apply only to the dedicated Portal PostgreSQL database after review.
-- Never apply to the mobile RDS database.
CREATE TABLE IF NOT EXISTS portal.manager_notification_events
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    manager_subject varchar(200) NOT NULL,
    event_type varchar(40) NOT NULL,
    title varchar(240) NOT NULL,
    summary varchar(1000) NOT NULL,
    source_type varchar(60) NOT NULL,
    source_id varchar(200) NOT NULL,
    occurred_at timestamptz NOT NULL,
    priority varchar(16) NOT NULL DEFAULT 'normal',
    action_path varchar(500),
    deduplication_key varchar(240) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_manager_notification_dedupe UNIQUE (tenant_id, manager_subject, deduplication_key),
    CONSTRAINT ck_manager_notification_priority CHECK (priority IN ('normal','important','urgent')),
    CONSTRAINT ck_manager_notification_type CHECK
      (event_type IN ('new_request','new_reminder','document_deadline','new_message',
       'new_booking','approval_required','task_assigned','task_overdue','system_update'))
);
CREATE INDEX IF NOT EXISTS ix_manager_notifications_inbox
    ON portal.manager_notification_events (tenant_id, manager_subject, occurred_at DESC);

CREATE TABLE IF NOT EXISTS portal.manager_notification_receipts
(
    tenant_id uuid NOT NULL,
    manager_subject varchar(200) NOT NULL,
    notification_id uuid NOT NULL,
    read_at timestamptz,
    dismissed_at timestamptz,
    PRIMARY KEY (tenant_id, manager_subject, notification_id),
    CONSTRAINT fk_manager_notification_receipt
      FOREIGN KEY (notification_id) REFERENCES portal.manager_notification_events(id)
);
CREATE INDEX IF NOT EXISTS ix_manager_notification_unread
    ON portal.manager_notification_receipts (tenant_id, manager_subject)
    WHERE read_at IS NULL AND dismissed_at IS NULL;

-- The prior login timestamp is retained so the next login can show the delta.
-- The login handler must read previous_login_at and update current_login_at in one transaction.
CREATE TABLE IF NOT EXISTS portal.manager_login_state
(
    tenant_id uuid NOT NULL,
    manager_subject varchar(200) NOT NULL,
    previous_login_at timestamptz,
    last_login_at timestamptz,
    updated_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (tenant_id, manager_subject)
);

CREATE TABLE IF NOT EXISTS portal.manager_todo_items
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    assigned_manager_subject varchar(200) NOT NULL,
    title varchar(240) NOT NULL,
    description varchar(1500) NOT NULL DEFAULT '',
    source_type varchar(60) NOT NULL,
    source_id varchar(200) NOT NULL,
    status varchar(20) NOT NULL DEFAULT 'open',
    priority varchar(16) NOT NULL DEFAULT 'normal',
    due_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    completed_at timestamptz,
    CONSTRAINT uq_manager_todo_source UNIQUE
      (tenant_id, assigned_manager_subject, source_type, source_id),
    CONSTRAINT ck_manager_todo_status CHECK
      (status IN ('open','in_progress','blocked','done','cancelled')),
    CONSTRAINT ck_manager_todo_priority CHECK (priority IN ('normal','important','urgent'))
);
CREATE INDEX IF NOT EXISTS ix_manager_todo_board
    ON portal.manager_todo_items (tenant_id, assigned_manager_subject, due_at)
    WHERE status IN ('open','in_progress','blocked');

DO $$
DECLARE table_name text;
BEGIN
    FOREACH table_name IN ARRAY ARRAY[
      'manager_notification_events',
      'manager_notification_receipts',
      'manager_login_state',
      'manager_todo_items'
    ]
    LOOP
      EXECUTE format('ALTER TABLE portal.%I ENABLE ROW LEVEL SECURITY', table_name);
      EXECUTE format('ALTER TABLE portal.%I FORCE ROW LEVEL SECURITY', table_name);
      EXECUTE format('DROP POLICY IF EXISTS %I_tenant_isolation ON portal.%I', table_name, table_name);
      EXECUTE format(
        'CREATE POLICY %I_tenant_isolation ON portal.%I
         USING (tenant_id = NULLIF(current_setting(''portal.tenant_id'', true), '''')::uuid)
         WITH CHECK (tenant_id = NULLIF(current_setting(''portal.tenant_id'', true), '''')::uuid)',
        table_name, table_name);
    END LOOP;
END $$;

COMMENT ON TABLE portal.manager_notification_events IS
  'Durable per-manager event inbox for all new Portal activity since last login.';
COMMENT ON TABLE portal.manager_login_state IS
  'Atomic login cursor used to calculate activity delta since the previous login.';
COMMENT ON TABLE portal.manager_todo_items IS
  'Unified actionable To do board for overdue and current tasks assigned to a manager.';

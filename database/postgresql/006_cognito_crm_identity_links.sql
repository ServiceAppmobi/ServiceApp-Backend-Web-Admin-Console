-- Identity links are Portal-owned security metadata, not copied CRM records.
-- Populate/revoke only through a controlled operator workflow after out-of-band identity proof.
-- The runtime API role must have SELECT only; it must not be able to create or alter links.
CREATE SCHEMA IF NOT EXISTS portal;

CREATE TABLE IF NOT EXISTS portal.cognito_crm_identity_links
(
    id uuid PRIMARY KEY,
    cognito_sub varchar(200) NOT NULL,
    crm_contact_id uuid NOT NULL,
    verified_at timestamptz NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar(200) NOT NULL,
    revoked_at timestamptz NULL,
    revoked_by varchar(200) NULL,
    CONSTRAINT ck_cognito_crm_identity_link_subject CHECK (length(trim(cognito_sub)) > 0),
    CONSTRAINT ck_cognito_crm_identity_link_creator CHECK (length(trim(created_by)) > 0),
    CONSTRAINT ck_cognito_crm_identity_link_revocation CHECK (
        (revoked_at IS NULL AND revoked_by IS NULL) OR
        (revoked_at IS NOT NULL AND revoked_by IS NOT NULL)
    )
);

-- A subject can have only one active CRM Contact link; a Contact can belong to
-- only one active Cognito subject. Revoked history remains auditable.
CREATE UNIQUE INDEX IF NOT EXISTS uq_portal_identity_link_active_subject
    ON portal.cognito_crm_identity_links (cognito_sub)
    WHERE revoked_at IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS uq_portal_identity_link_active_contact
    ON portal.cognito_crm_identity_links (crm_contact_id)
    WHERE revoked_at IS NULL;

REVOKE ALL ON portal.cognito_crm_identity_links FROM PUBLIC;
-- After the dedicated Portal runtime role is provisioned, grant it SELECT only.
-- Do not grant INSERT/UPDATE/DELETE to the API runtime role.

COMMENT ON TABLE portal.cognito_crm_identity_links IS
    'Operator-verified mapping from Cognito subject to Dynamics CRM Contact GUID. Never self-service or email/phone inferred.';
COMMENT ON COLUMN portal.cognito_crm_identity_links.verified_at IS
    'Timestamp when an operator completed the approved identity-proofing process.';
COMMENT ON COLUMN portal.cognito_crm_identity_links.created_by IS
    'Auditable operator/service identity that created the link; never a browser-supplied actor.';
COMMENT ON COLUMN portal.cognito_crm_identity_links.revoked_at IS
    'Set to revoke access immediately; keep the row as audit history.';
COMMENT ON COLUMN portal.cognito_crm_identity_links.crm_contact_id IS
    'Reference to the authoritative Dynamics Contact; CRM data itself is not copied into Portal storage.';

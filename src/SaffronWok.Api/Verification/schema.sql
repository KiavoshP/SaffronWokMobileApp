CREATE TABLE IF NOT EXISTS phone_verification_challenges (
    id uuid PRIMARY KEY,
    phone text NOT NULL UNIQUE,
    code_hash bytea NOT NULL,
    is_local_test boolean NOT NULL,
    issued_at timestamptz NOT NULL DEFAULT now(),
    expires_at timestamptz NOT NULL,
    attempts_remaining integer NOT NULL CHECK (attempts_remaining BETWEEN 0 AND 5),
    consumed_at timestamptz
);

CREATE TABLE IF NOT EXISTS phone_verification_receipts (
    token_hash bytea PRIMARY KEY,
    phone text NOT NULL,
    is_local_test boolean NOT NULL,
    expires_at timestamptz NOT NULL,
    consumed_at timestamptz
);

CREATE TABLE IF NOT EXISTS phone_verification_sms_queue (
    id uuid PRIMARY KEY,
    encrypted_text bytea NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    expires_at timestamptz NOT NULL,
    lease_id uuid,
    leased_until timestamptz
);

ALTER TABLE phone_verification_sms_queue
    ADD COLUMN IF NOT EXISTS dispatch_state text,
    ADD COLUMN IF NOT EXISTS dispatch_attempts integer NOT NULL DEFAULT 0;

-- Keep outcomes after a job is requeued, acknowledged or purged so retries can replay them.
CREATE TABLE IF NOT EXISTS phone_verification_sms_outcomes (
    job_id uuid NOT NULL,
    lease_id uuid NOT NULL,
    outcome text NOT NULL,
    response_state text NOT NULL,
    PRIMARY KEY (job_id, lease_id)
);

CREATE INDEX IF NOT EXISTS ix_phone_verification_sms_queue_expiry
    ON phone_verification_sms_queue (expires_at);

CREATE TABLE IF NOT EXISTS customers (
    id uuid PRIMARY KEY,
    full_name text NOT NULL,
    phone text NOT NULL UNIQUE,
    password_hash text NOT NULL,
    is_local_test boolean NOT NULL
);

-- Existing customers may predate email collection.
ALTER TABLE customers ADD COLUMN IF NOT EXISTS email text;

CREATE TABLE IF NOT EXISTS customer_sessions (
    token_hash bytea PRIMARY KEY,
    customer_id uuid NOT NULL REFERENCES customers (id) ON DELETE CASCADE,
    expires_at timestamptz NOT NULL
);

CREATE INDEX IF NOT EXISTS ix_customer_sessions_expires_at ON customer_sessions (expires_at);

CREATE TABLE IF NOT EXISTS reward_qr_codes (
    id uuid PRIMARY KEY,
    customer_id uuid REFERENCES customers (id) ON DELETE SET NULL,
    pos_customer_ref uuid NOT NULL,
    tier_id integer NOT NULL CHECK (tier_id BETWEEN 1 AND 5),
    token_hash bytea NOT NULL UNIQUE,
    expires_at timestamptz NOT NULL,
    checkout_id uuid,
    pos_redemption_id uuid UNIQUE,
    confirmed_at timestamptz
);


ALTER TABLE reward_qr_codes ALTER COLUMN customer_id DROP NOT NULL;
ALTER TABLE reward_qr_codes DROP CONSTRAINT IF EXISTS reward_qr_codes_customer_id_fkey;
ALTER TABLE reward_qr_codes ADD CONSTRAINT reward_qr_codes_customer_id_fkey
    FOREIGN KEY (customer_id) REFERENCES customers (id) ON DELETE SET NULL;

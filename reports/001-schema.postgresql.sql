-- Luoc do tham chieu PostgreSQL 16+; migration SQL Server thuc te nam trong database/.
BEGIN;

CREATE TABLE IF NOT EXISTS public.users (
    user_id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    staff_id varchar(20) NOT NULL UNIQUE,
    full_name varchar(50) NOT NULL,
    email varchar(100),
    salt varchar(32) NOT NULL,
    password_hash varchar(64) NOT NULL,
    department varchar(30),
    requested_role varchar(20),
    phone varchar(10),
    consent boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT statement_timestamp(),
    last_login timestamptz,
    is_admin boolean NOT NULL DEFAULT false,
    approval_status varchar(20) NOT NULL DEFAULT 'PENDING',
    approved_role varchar(20),
    approved_at timestamptz,
    approved_by integer REFERENCES public.users(user_id),
    managed_room varchar(50) NOT NULL DEFAULT '',
    token_version integer NOT NULL DEFAULT 1,
    CONSTRAINT ck_users_requested_role CHECK (
        requested_role IS NULL OR requested_role IN ('Doctor', 'Nurse')),
    CONSTRAINT ck_users_approved_role CHECK (
        approved_role IS NULL OR approved_role IN ('Admin', 'Doctor', 'Nurse')),
    CONSTRAINT ck_users_approval_status CHECK (
        approval_status IN ('PENDING', 'APPROVED', 'REJECTED', 'SUSPENDED')),
    CONSTRAINT ck_users_token_version CHECK (token_version >= 1)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_users_email
    ON public.users (lower(email)) WHERE email IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_users_pending_approval
    ON public.users (approval_status, created_at)
    INCLUDE (staff_id, full_name, email, department, requested_role);

-- Bang rieng luu nhat ky bao mat (Audit Logs)
CREATE TABLE IF NOT EXISTS public.security_audit_logs (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    actor_staff_id varchar(20) NOT NULL,
    target_staff_id varchar(20),
    target_department_id varchar(50),
    action varchar(50) NOT NULL,
    result varchar(20) NOT NULL CHECK (result IN ('SUCCESS', 'FAILED')),
    created_at_utc timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_security_audit_logs_created
    ON public.security_audit_logs (created_at_utc DESC, id DESC);

-- Bang luu du lieu song CSI chuan FHIR tu ESP32
CREATE TABLE IF NOT EXISTS public.csi_records (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    room_number varchar(50) NOT NULL,
    fhir_observation_json text NOT NULL,
    recorded_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_csi_records_room_time
    ON public.csi_records (room_number, recorded_at DESC);

COMMIT;

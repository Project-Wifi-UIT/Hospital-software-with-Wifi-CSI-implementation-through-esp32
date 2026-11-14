-- Ban thiet ke PostgreSQL tham khao cho bao cao cu.
-- Ung dung dang dung SQL Server; khong chay tep nay thay cho migration trong database/.
-- PostgreSQL 16+ reference schema for a NEW database.
-- Run as the schema owner. This does not migrate SQL Server records.
-- IF NOT EXISTS does not repair an existing table with a different shape.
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
    CONSTRAINT ck_users_requested_role CHECK (
        requested_role IS NULL OR requested_role IN
        ('Doctor', 'Nurse', 'Edge_Engineer')),
    CONSTRAINT ck_users_approved_role CHECK (
        approved_role IS NULL OR approved_role IN
        ('Doctor', 'Nurse', 'Edge_Engineer')),
    CONSTRAINT ck_users_approval_status CHECK (
        approval_status IN ('PENDING', 'APPROVED', 'REJECTED'))
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_users_email
    ON public.users (lower(email)) WHERE email IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_users_pending_approval
    ON public.users (approval_status, created_at)
    INCLUDE (staff_id, full_name, email, department, requested_role);

CREATE TABLE IF NOT EXISTS public.approval_audit (
    audit_id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    admin_user_id integer NOT NULL REFERENCES public.users(user_id),
    staff_user_id integer NOT NULL REFERENCES public.users(user_id),
    decision varchar(20) NOT NULL CHECK (
        decision IN ('APPROVED', 'REJECTED')),
    approved_role varchar(20) CHECK (
        approved_role IS NULL OR approved_role IN
        ('Doctor', 'Nurse', 'Edge_Engineer')),
    action_at timestamptz NOT NULL
);

COMMIT;

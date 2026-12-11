# Revoke protected appointments before deleting a staff account

An actor may delete another person's account only through a current appointment with `ManageAccounts` that covers all of the target's verified units. Self-deletion and deletion of a current Owner or root holder are prohibited.

An Owner can suspend an eligible protected non-root account under the 0.9.1 suspension rules. Permanent deletion requires prior revocation of any protected appointments the person still holds. This keeps the decision to end an appointment explicit in its own history.

When scoped authority is disabled, the server rejects account deletion and the desktop client explains that deletion requires scoped authority. The legacy administrator flag alone cannot establish unit coverage or the target's protected appointments.

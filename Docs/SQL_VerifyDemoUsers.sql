-- Marks the hard-coded admin as verified and clears any lockout (the app also does this at every start-up).
USE AeroFlowDB;
UPDATE usr.Users SET EmailConfirmed = 1, LockoutEnd = NULL, AccessFailedCount = 0 WHERE NormalizedEmail = N'ADMIN@AEROFLOW.COM';
SELECT UserName, Email, EmailConfirmed, LockoutEnd FROM usr.Users WHERE NormalizedEmail = N'ADMIN@AEROFLOW.COM';

-- Optional clean-up: removes the earlier demo accounts user@aeroflow.com and staff@aeroflow.com
-- (and admin@aeroflow.local / clerk@aeroflow.local / customer@aeroflow.local if they exist).
-- An account that already has bookings is kept (database relationships forbid deleting it) and is just deactivated.
USE AeroFlowDB;
DECLARE @Old TABLE (Id NVARCHAR(450));
INSERT INTO @Old SELECT Id FROM usr.Users WHERE NormalizedEmail IN
 (N'USER@AEROFLOW.COM', N'STAFF@AEROFLOW.COM', N'ADMIN@AEROFLOW.LOCAL', N'CLERK@AEROFLOW.LOCAL', N'CUSTOMER@AEROFLOW.LOCAL');

-- deactivate the ones that cannot be deleted
UPDATE usr.Users SET LockoutEnabled = 1, LockoutEnd = '9999-12-31'
WHERE Id IN (SELECT Id FROM @Old) AND (Id IN (SELECT UserId FROM resv.Bookings) OR Id IN (SELECT UserId FROM usr.SkyMilesTransactions));

-- delete the rest
DELETE FROM usr.UserRoles WHERE UserId IN (SELECT Id FROM @Old) AND UserId NOT IN (SELECT UserId FROM resv.Bookings) AND UserId NOT IN (SELECT UserId FROM usr.SkyMilesTransactions);
DELETE FROM usr.Users WHERE Id IN (SELECT Id FROM @Old) AND Id NOT IN (SELECT UserId FROM resv.Bookings) AND Id NOT IN (SELECT UserId FROM usr.SkyMilesTransactions);
SELECT UserName, Email, LockoutEnd FROM usr.Users;

-- Adds a NEW staff member manually. Staff are never OTP-verified and cannot sign up on the website.
-- The new person gets the SAME password as admin@aeroflow.com (aeroflow123) by copying its password hash;
-- they can be given another password later through the app's "Forgot password" or by editing this hash.
-- Edit the values in the "SET" block, then run.
USE AeroFlowDB;
DECLARE @Email      NVARCHAR(256) = N'new.clerk@aeroflow.com';
DECLARE @UserName   NVARCHAR(256) = N'new.clerk';
DECLARE @FirstName  NVARCHAR(60)  = N'New';
DECLARE @LastName   NVARCHAR(60)  = N'Clerk';
DECLARE @Role       NVARCHAR(256) = N'Clerk';          -- 'Clerk' or 'Admin'
DECLARE @Id         NVARCHAR(450) = CONVERT(NVARCHAR(450), NEWID());
DECLARE @Hash       NVARCHAR(MAX) = (SELECT PasswordHash FROM usr.Users WHERE NormalizedEmail = N'ADMIN@AEROFLOW.COM');

INSERT INTO usr.Users
 (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PasswordHash, SecurityStamp, ConcurrencyStamp,
  PhoneNumber, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnd, LockoutEnabled, AccessFailedCount,
  FirstName, LastName, Address, Sex, Age, EncryptedCardNumber, CardLast4, SkyMiles, CreatedUtc)
VALUES
 (@Id, @UserName, UPPER(@UserName), @Email, UPPER(@Email), 1, @Hash, CONVERT(NVARCHAR(MAX), NEWID()), CONVERT(NVARCHAR(MAX), NEWID()),
  N'+92 300 0000000', 0, 0, NULL, 1, 0,
  @FirstName, @LastName, N'Staff address', N'Other', 30, NULL, NULL, 0, SYSUTCDATETIME());

INSERT INTO usr.UserRoles (UserId, RoleId) SELECT @Id, Id FROM usr.Roles WHERE Name = @Role;
SELECT UserName, Email, EmailConfirmed FROM usr.Users WHERE Id = @Id;

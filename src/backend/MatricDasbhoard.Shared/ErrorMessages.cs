namespace MatricDasbhoard.Shared;

/// <summary>
/// User-facing error messages organized by domain area.
/// Constants are used in <c>Result.Failure()</c> calls so that messages remain consistent,
/// greppable, and easy to extract into translation keys later.
/// <para>
/// All client-facing messages must be static constants - never interpolate runtime values
/// (role names, user IDs, framework error descriptions) into error responses.
/// Log runtime details server-side via <c>ILogger</c> instead.
/// </para>
/// </summary>
public static class ErrorMessages
{
    /// <summary>
    /// Authentication error messages.
    /// </summary>
    public static class Auth
    {
        public const string LoginInvalidCredentials = "Invalid username or password.";
        public const string LoginAccountLocked = "Account is temporarily locked. Please try again later or contact an administrator.";
        public const string RegisterRoleAssignFailed = "Account was created but role assignment failed. Please contact an administrator.";
        public const string TokenMissing = "Refresh token is missing.";
        public const string TokenNotFound = "Refresh token not found.";
        public const string TokenInvalidated = "Refresh token has been invalidated.";
        public const string TokenReused = "Invalid refresh token.";
        public const string TokenExpired = "Refresh token has expired.";
        public const string TokenUserNotFound = "Token owner not found.";
        public const string NotAuthenticated = "User is not authenticated.";
        public const string InsufficientPermissions = "You do not have the required permissions for this action.";
        public const string UserNotFound = "User not found.";
        public const string PasswordIncorrect = "Current password is incorrect.";
        public const string ResetPasswordFailed = "Password reset failed. The link may have expired or already been used.";
        public const string ResetPasswordTokenInvalid = "Invalid or expired password reset token.";
        public const string EmailVerificationFailed = "Email verification failed. The link may have expired or already been used.";
        public const string EmailAlreadyVerified = "Email address is already verified.";
        public const string PasswordSameAsCurrent = "New password must be different from your current password.";
        public const string CaptchaInvalid = "CAPTCHA verification failed. Please try again.";
    }

    /// <summary>
    /// Two-factor authentication error messages.
    /// </summary>
    public static class TwoFactor
    {
        public const string SetupFailed = "Failed to set up two-factor authentication.";
        public const string VerificationFailed = "The verification code is invalid. Please try again.";
        public const string AlreadyEnabled = "Two-factor authentication is already enabled.";
        public const string NotEnabled = "Two-factor authentication is not enabled.";
        public const string DisableFailed = "Failed to disable two-factor authentication.";
        public const string ChallengeNotFound = "Two-factor challenge not found or expired.";
        public const string ChallengeLocked = "Too many failed attempts. Please log in again.";
        public const string RecoveryCodeInvalid = "The recovery code is invalid.";
        public const string InvalidCode = "The two-factor code is invalid.";
    }

    /// <summary>
    /// User self-service error messages.
    /// </summary>
    public static class User
    {
        public const string NotAuthenticated = "User is not authenticated.";
        public const string NotFound = "User not found.";
        public const string DeleteInvalidPassword = "Invalid password.";
        public const string PhoneNumberTaken = "This phone number is already in use.";
        public const string UpdateFailed = "Failed to update profile.";
        public const string DeleteFailed = "Failed to delete account.";
        public const string LastSuperuserCannotDelete = "Cannot delete your account while you are the last superuser.";
    }

    /// <summary>
    /// Administrative operation error messages.
    /// </summary>
    public static class Admin
    {
        public const string UserNotFound = "User not found.";
        public const string HierarchyInsufficient = "You do not have sufficient privileges to manage this user.";
        public const string RoleAssignAboveRank = "Cannot assign a role at or above your own rank.";
        public const string RoleRemoveAboveRank = "Cannot remove a role at or above your own rank.";
        public const string RoleSelfRemove = "Cannot remove a role from your own account.";
        public const string LockSelfAction = "Cannot lock your own account.";
        public const string DeleteSelfAction = "Cannot delete your own account.";
        public const string EmailVerificationRequired = "User must have a verified email address before being assigned this role.";
        public const string EmailAlreadyRegistered = "A user with this email address already exists.";
        public const string RoleAssignEscalation = "Cannot assign a role that grants permissions you do not hold.";
        public const string RoleNotFound = "Role not found.";
        public const string RoleAlreadyAssigned = "User already has this role.";
        public const string RoleNotAssigned = "User does not have this role.";
        public const string LastRoleHolder = "Cannot remove this role - this is the last user holding it.";
        public const string RoleAssignFailed = "Failed to assign role.";
        public const string RoleRemoveFailed = "Failed to remove role.";
        public const string LockFailed = "Failed to lock user account.";
        public const string UnlockFailed = "Failed to unlock user account.";
        public const string DeleteFailed = "Failed to delete user account.";
        public const string EmailVerificationFailed = "Failed to verify email address.";
        public const string CreateUserFailed = "Failed to create user account.";
        public const string LastSuperuserCannotDelete = "Cannot delete this user - they are the last superuser.";
        public const string TwoFactorNotEnabled = "Two-factor authentication is not enabled for this user.";
        public const string DisableTwoFactorSelfAction = "You cannot disable your own two-factor authentication from the admin panel.";
        public const string DisableTwoFactorFailed = "Failed to disable two-factor authentication.";
    }

    /// <summary>
    /// Role management error messages.
    /// </summary>
    public static class Roles
    {
        public const string SystemRoleCannotBeDeleted = "System roles cannot be deleted.";
        public const string SystemRoleCannotBeRenamed = "System roles cannot be renamed.";
        public const string RoleNotFound = "Role not found.";
        public const string RoleNameTaken = "A role with this name already exists.";
        public const string RoleHasUsers = "Cannot delete a role that has users assigned to it.";
        public const string InvalidPermission = "One or more permission values are invalid.";
        public const string SystemRoleNameReserved = "This name is reserved for a system role.";
        public const string SuperuserPermissionsFixed = "Superuser permissions cannot be modified.";
        public const string CannotGrantUnheldPermission = "Cannot grant permissions that you do not hold.";
        public const string CreateFailed = "Failed to create role.";
        public const string UpdateFailed = "Failed to update role.";
        public const string DeleteFailed = "Failed to delete role.";
    }

    /// <summary>
    /// Pagination error messages.
    /// </summary>
    public static class Pagination
    {
        public const string InvalidPage = "Page number must be positive.";
        public const string InvalidPageSize = "Page size must be positive.";
    }

    /// <summary>
    /// Server-level error messages.
    /// </summary>
    public static class Server
    {
        public const string InternalError = "An internal error occurred.";
    }

    /// <summary>
    /// Job scheduling error messages.
    /// </summary>
    public static class Jobs
    {
        public const string NotFound = "Job not found.";
        public const string TriggerFailed = "Failed to trigger job.";
        public const string RestoreFailed = "Failed to restore jobs.";
    }

    /// <summary>
    /// Security infrastructure error messages (CSRF, origin validation).
    /// </summary>
    public static class Security
    {
        public const string CrossOriginRequestBlocked = "Cross-origin requests are not allowed.";
    }

    /// <summary>
    /// Avatar upload and processing error messages.
    /// </summary>
    public static class Avatar
    {
        public const string FileTooLarge = "The file exceeds the maximum allowed size of 5 MB.";
        public const string UnsupportedFormat = "Unsupported image format. Allowed formats: JPEG, PNG, WebP, GIF.";
        public const string ProcessingFailed = "Failed to process the avatar image.";
        public const string NotFound = "Avatar not found.";
    }

    /// <summary>
    /// External authentication (OAuth2) error messages.
    /// </summary>
    public static class ExternalAuth
    {
        public const string ProviderNotConfigured = "The requested authentication provider is not configured.";
        public const string InvalidState = "Invalid or missing OAuth state token.";
        public const string StateExpired = "OAuth state token has expired. Please try again.";
        public const string EmailNotVerified = "Your email address must be verified before linking an external account. Please verify your email first.";
        public const string AlreadyLinkedToOtherUser = "This external account is already linked to another user.";
        public const string ProviderNotLinked = "This provider is not linked to your account.";
        public const string CannotUnlinkLastMethod = "Cannot unlink this provider because it is your only sign-in method. Set a password first.";
        public const string CodeExchangeFailed = "Failed to exchange the authorization code with the provider.";
        public const string ProviderError = "The external authentication provider returned an error.";
        public const string InvalidRedirectUri = "The provided redirect URI is not allowed.";
        public const string PasswordAlreadySet = "A password is already set for this account.";
        public const string PasswordSetFailed = "Failed to set the password. Please try again.";
        public const string UnknownProvider = "The specified authentication provider is not recognized.";
        public const string ClientSecretRequired = "A client secret is required when enabling a provider that has no existing secret.";
        public const string TestConnectionInvalidCredentials = "The provider rejected the credentials. Verify the client ID and secret are correct.";
        public const string TestConnectionProviderUnreachable = "Could not reach the authentication provider. Please try again later.";
        public const string TestConnectionNotConfigured = "No credentials are configured for this provider.";
    }

    /// <summary>
    /// Generic entity operation error messages (repository layer).
    /// </summary>
    public static class Entity
    {
        public const string AddFailed = "Failed to add entity.";
        public const string NotFound = "Entity not found.";
        public const string NotDeleted = "Entity could not be deleted.";
    }

    /// <summary>
    /// Public dashboard error messages.
    /// </summary>
    public static class Dashboard
    {
        public const string SchoolNotFound = "School not found.";
        public const string SubjectNotFound = "Subject not found.";
    }

    /// <summary>
    /// Object storage error messages.
    /// </summary>
    public static class FileStorage
    {
        public const string NotFound = "File not found.";
        public const string ListFailed = "Failed to list files in storage.";
        public const string ReadFailed = "Failed to retrieve file from storage.";
        public const string AlreadyExists = "A file already exists at this location.";
        public const string UploadFailed = "Failed to upload file to storage.";
    }

    /// <summary>
    /// Past exam paper catalog and upload error messages.
    /// </summary>
    public static class PastPapers
    {
        public const string InvalidId = "The past paper identifier is not valid.";
        public const string NotFound = "Past paper not found.";
        public const string CatalogUnavailable = "The past paper catalog is temporarily unavailable. Please try again later.";
        public const string InvalidFile = "The file must be a non-empty PDF document of at most 50 MB.";
        public const string InvalidSubject = "The subject is not a recognised past paper subject.";
        public const string InvalidYear = "The year is outside the supported range.";
        public const string InvalidSession = "The examination session is not valid.";
        public const string InvalidFileName = "The file name is empty or contains no valid characters.";
        public const string MetadataMismatch = "The file name conflicts with the selected subject, year, or session.";
        public const string AlreadyExists = "A past paper with this file name already exists for the selected subject, year, and session.";
        public const string UploadFailed = "The past paper could not be stored. Please try again later.";
        public const string ThumbnailRenderFailed = "The PDF could not be rendered as a thumbnail.";
        public const string ThumbnailStorageFailed = "The thumbnail could not be read or stored. Please try again later.";
        public const string TextExtractionFailed = "The PDF text could not be extracted.";
        public const string TextExtractionUnavailable = "PDF text extraction is temporarily unavailable. Please try again later.";
        public const string IndexStorageFailed = "The past paper text index could not be read or updated. Please try again later.";
        public const string SearchUnavailable = "Past paper search is temporarily unavailable. Please try again later.";
        public const string AskNotConfigured = "Answering questions about past papers is not available right now.";
        public const string AskUnavailable = "The answer service is temporarily unavailable. Please try again later.";
        public const string AskEmailNotConfirmed = "Verify your email address before asking questions about past papers.";
    }

    /// <summary>
    /// School search index maintenance error messages.
    /// </summary>
    public static class SearchIndex
    {
        public const string Unavailable = "The search service is unavailable. The index was not updated.";
        public const string RebuildFailed = "The search index could not be updated.";
    }
}

# Enable public Google sign-in for Wideska

This is the maintainer setup guide. End users of a configured public build only
select **Connect Google Calendar**, choose an account in their browser and grant
calendar access. They do not create Cloud projects or import files.

## Current readiness

The application supports a bundled Desktop OAuth client and preserves imported
custom clients as an advanced option. No production client or approved domain is
provided in this repository. Ordinary source builds therefore show an explicit
configuration notice and retain the advanced JSON option.

Google Calendar is the only supported calendar provider. Yandex, Outlook, CalDAV
and other integrations are future roadmap items, not connection choices.

## Register the application once

1. Create a Google Cloud project for **Wideska Widget** and enable Google Calendar API.
2. Configure Google Auth platform branding with the product name, support email
   and developer contact details. Select an external audience for public accounts.
3. Publish a real application homepage and privacy policy on a domain you control.
   Describe calendar reading, event creation/time changes, encrypted local caches,
   local task data, account disconnection and Google access revocation accurately.
   Verify domain ownership as required by Google. A repository README alone does
   not replace the required verified application pages.
4. Declare only the scopes the current application uses:
   - `https://www.googleapis.com/auth/calendar.readonly`
   - `https://www.googleapis.com/auth/calendar.events`
5. Create an OAuth client of type **Desktop app**. Download its JSON into a
   private directory outside the repository. Do not use a Web application client,
   service account key or a user's saved token file.
6. During testing, add explicit test users and verify the browser flow with those
   accounts. Testing mode is not public availability and can issue short-lived
   refresh tokens for these scopes.
7. Prepare the required scope-use demonstration and submit the application and
   scopes for Google's production verification. Wait for the required approval
   and production audience settings before advertising sign-in for all users.

Google registration, domain ownership and review are external steps. A successful
local build cannot prove approval, remove an unverified-app warning or override
Google Workspace administrator restrictions.

## Build the public Windows release

Run from the repository root:

```powershell
./tools/Build-PublicGoogleRelease.ps1 `
  -OAuthClientFile 'C:\Private\Wideska\desktop-oauth.json'
```

The script validates the Desktop JSON structure, builds with the shared client,
runs the full synthetic regression suite and then publishes a self-contained
Windows x64 executable under `artifacts/public-google-release`. It does not
publish a GitHub Release or submit the application to Google.

The equivalent MSBuild options are:

```powershell
dotnet publish Wideska/Wideska.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:GoogleOAuthClientFile='C:\Private\Wideska\desktop-oauth.json' `
  -p:RequirePublicGoogleSignIn=true
```

`RequirePublicGoogleSignIn` rejects a missing configuration. A bundled client is
validated by the runtime and regression suite; do not skip the full-suite build
against the same file used for publishing.

Only Desktop OAuth application configuration is bundled. Desktop clients are
public clients: configuration in an executable is extractable and must not be
treated as a confidential server secret. Never bundle account access/refresh
tokens, service account keys or personal settings. The existing authorization
uses the system browser, a loopback callback, state validation and PKCE. User
tokens remain encrypted with Windows DPAPI for the signed-in Windows user.

No Google password is collected by Wideska. No authentication backend or new
third-party calendar service is introduced.

## Verify the resulting build

- Start with a new Windows profile or isolated app data; the primary connection
  button must be enabled without importing JSON.
- Confirm the browser shows the intended Wideska application identity and scopes.
- Sign in with an account outside the development test-user list after approval.
- Check initial synchronization, event creation, movement, resizing and restart.
- Verify revocation/disconnection and administrator-denied access recover clearly.
- Expand **Advanced connection** and confirm custom JSON takes precedence.
  After disconnecting, **Use Wideska Google connection** restores the shared client.
- Keep existing installations on their saved custom clients unless the user
  explicitly chooses to switch. Existing refresh tokens are client-specific.

Official references:
[Desktop OAuth and PKCE](https://developers.google.com/identity/protocols/oauth2/native-app),
[sensitive-scope verification](https://developers.google.com/identity/protocols/oauth2/production-readiness/sensitive-scope-verification),
[production policy requirements](https://developers.google.com/identity/protocols/oauth2/production-readiness/policy-compliance).

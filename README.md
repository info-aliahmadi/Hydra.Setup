# Hydra Setup

Local .NET 10 Blazor preview. Run from clothingshop.setup with the .NET 10 SDK.

```powershell
dotnet test Hydra.Setup.slnx
dotnet run --project Hydra.Setup
```

Open http://localhost:8085/install and enter the code from the terminal. The code expires after 15 minutes or five failed attempts. A successful exchange creates a 30-minute browser session. Restart the application to reset access. Stop with Ctrl+C.

The welcome page is statically rendered. The requirements component uses Interactive Server and checks the OS, processor architecture, runtime and temporary storage. Choose Database to open the PostgreSQL form. Each submission checks the setup session and antiforgery token and opens a short-lived connection without pooling.

Test connection reads the PostgreSQL table catalog. When the target is missing and creation is checked, it connects to the postgres maintenance database to check CREATEDB or superuser privileges and whether the server is writable. Testing never creates the database. A successful check does not verify migration privileges or prove that the database is empty of all objects.

Show password toggles visibility. Testing leaves the form intact. Using the wizard's navigation links stores unfinished database and shop fields in encrypted server memory for the setup session. The authenticated form restores the password masked. Restarting setup clears these drafts. Remote servers require a trusted TLS certificate matching the host. Database provisioning and migrations are still pending.

Choose Shop configuration on the database screen to preview the shop form even without testing a connection. Save the name, domain, contact email, language, currency, time zone and optional PNG or JPEG logo (up to 1 MB). These settings survive page reloads in the single running setup process. Restarting clears them. They are not applied to the live storefront.

Select Administrator on the shop screen. Enter a full name, sign-in email, optional phone number and matching passwords of at least 12 characters. Use sample credentials for the preview. The wizard validates the form and stores an encrypted session draft only. Back navigation also preserves unfinished drafts. The installation engine must revalidate the draft and check uniqueness before creating an Identity account or granting roles.

Choose Review to check the latest drafts. Edit links return to each section. A changed database connection requires a new test. Unsaved shop and administrator details are flagged. The server renders only display fields on this page. Viewing Review or generating files does not modify PostgreSQL.

### Initialize a new shop

Build the backend with `dotnet build ../clothingshop.backend/Hydra.Web` from the setup directory. The development wizard uses its Debug net10.0 output. A packaged release can set `Setup__BackendDirectory` to a trusted directory containing Hydra.Web.dll, its runtime files and sanitized appsettings.json.

After generating configuration, check the target host and database name on Review. Confirm the new database and select Initialize database. This step writes to PostgreSQL. It creates a missing database only when requested, rejects unrelated objects, applies EF migrations and commits settings, variants and the first Identity administrator together. Sample products are unpublished. The running shop is not switched to this database.

### Progress and recovery

Open /install/progress after unlocking to preview the eight operations. Confirming initialization on Review starts a background job. The progress page polls for stage changes and can be refreshed at any time. The percentage counts completed stages rather than estimating time remaining.

For an interrupted installation, restart setup with the same operating system account and state directory, then unlock using the newly printed code. The progress page restores the confirmed package. Re-enter the administrator password and select Resume installation. The password is never checkpointed. The database lock prevents overlapping workers. EF skips applied migrations and the settings, catalog and Identity transaction is retried together. If PostgreSQL committed just before interruption, the same installation ID returns success without changing the account.

Use a private, persistent directory outside the web root for Setup__StateDirectory, shared by releases of the same shop. By default it is under the setup account's local application data directory at Hydra/Setup, scoped to the content root. Protect the checkpoint and key ring together. Before confirmation ordinary draft forms remain session-only. After confirmation the destination is locked. Rejected targets can be corrected before migration starts. Never remove an installation marker to force a fresh install.

The wizard retains an encrypted deployment package outside the web root under the setup account's local application data directory, Hydra/Installations/{installation ID}. Protect that directory and its key ring. The administrator password is sent through standard input and excluded from the package. Run the worker and subsequent backend under the same service identity with a persistent ASP.NET Data Protection key ring so notification settings remain readable.

### Finish and lock setup

The installer uses English regardless of the storefront language. Preview the final checks at /install/completion after unlocking. Confirming completion is available only after the database is initialized and both deployed applications pass checks. This step does not deploy or start the shop.

Run the backend with the generated configuration on loopback port 5000 and the Next.js production build on loopback port 3000. Use Setup__BackendPort and Setup__FrontendPort to change the probe ports. Keep the same Setup__StateDirectory across releases. The checks reject redirects, verify the database installation ID, match the frontend origin and public push key, and load the storefront and sign-in pages. Test public HTTPS and dashboard access separately before confirming.

Confirmation rechecks the services, writes installed.json atomically, revokes setup access, removes the recovery checkpoint and redirects to a one-use receipt at /installation-complete. The wizard shuts down after the receipt or after one minute. It will not issue another code with that state directory. Keep the marker and the encrypted deployment package. The reverse proxy must forward the temporary receipt route during handoff and return 404 for setup routes after completion.

Keep this preview local. The console displays the code and the HTTP listener accepts loopback hosts only. Before exposing setup, implement trusted proxy configuration, HTTPS, protected code delivery, session expiry for active circuits and service-manager shutdown on completion.

See [configuration inventory](CONFIGURATION.md) and [installation roadmap](../INSTALLATION_PLAN.md).

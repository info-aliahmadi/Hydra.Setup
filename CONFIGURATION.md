# Reusable applications and runtime configuration

## Build once per target platform

Run these commands from the repository root on a Linux x64 build host with the locked dependencies.
Use a clean checkout without local environment files or shop data. Never distribute the workspace.

    (cd clothingshop.frontend && npm ci && npm run build && npm run test:standalone)
    dotnet publish clothingshop.backend/Hydra.Web -c Release -r linux-x64 --self-contained true -p:HydraRelease=true -o artifacts/backend
    dotnet publish clothingshop.setup/Hydra.Setup -c Release -r linux-x64 --self-contained true -o artifacts/setup

The frontend artifact is clothingshop.frontend/.next/standalone. The npm postbuild step includes
public and .next/static and removes traced dotenv files. Start it with node server.js from the
artifact directory. Build on the target platform so native Node modules match. Catalog display
priorities remain optional build customizations. Keep their defaults for a generic release.

The backend publish flag selects appsettings.example.json as appsettings.json. Always use a fresh
output directory. Keep setup and backend in sibling directories and preserve executable permissions.
The wizard invokes Hydra.Web directly for self-contained publishes and supports dotnet with a DLL
during development.

## Assign a shop at startup

- Point HYDRA_CONFIG_FILE at the absolute path of the generated backend JSON. The file is required
  when specified. Environment variables and command line arguments take precedence. Restart after
  changing the file. Wizard-managed shops run migrations through the installation worker.
- Set HYDRA_DATA_DIRECTORY to an absolute persistent directory for uploads, avatars and backups.
  Set DataProtection__KeyDirectory to the same persistent key directory for the setup worker and
  backend. Restrict access to the service accounts. Preserve keys when upgrading.
- Supply the generated frontend environment to the Node process. HYDRA_PUBLIC_ORIGIN must match
  the origin of NEXTAUTH_URL, which ends in /internal/auth. Keep NEXTAUTH_SECRET private.
  HYDRA_VAPID_PUBLIC_KEY identifies the shop for the readiness check.
- Route browser /api requests to the backend with the prefix stripped. Keep /internal/auth on
  Next.js. Server requests use INTERNAL_API_URL, normally http://127.0.0.1:5000. Keep readiness
  endpoints local. The proxy and service registration belong to the deployment phase.
- Verify robots.txt and sitemap.xml use the installed origin. Check /internal/ready on the frontend
  with X-Hydra-Origin and X-Hydra-Push-Key. A matching deployment returns 204 without a body.

## Payment methods and providers

The payment step saves a session draft. At installation, map its Method and Provider to
`Authentication:Payment:Method` and `Authentication:Payment:Provider`.
Use `Online` with either `PayPal` (USD or EUR) or `Zarinpal` (IRT).
For disabled checkout set the method to `Disabled` and clear the provider.
Bank transfer and cash on delivery remain valid historical methods. The wizard does
not activate them. Keep credentials for pending attempts available after switching providers.

Deploy the API and storefront together. Apply the `SeparatePaymentProvider` EF migration
before serving checkout traffic. It renames the payment column `payment_type_id` to
`payment_method_id` and adds `payment_provider_id` to both orders and payments.
The API now returns `paymentMethodId` and `paymentProviderId` on payment records.
Legacy values 0 and 1 become online payments with Zarinpal and PayPal respectively.
Values 2 and 3 and missing methods retain their original meaning.
If the temporary renumbered enum was deployed, reconcile affected rows before migration
because those values overlap the original IDs.

### Wallet top-ups and gift cards

Apply the `WalletCurrency` migration after `SeparatePaymentProvider`. Existing wallets
remain in tomans. Each user can have a separate wallet for each currency. The shop
displays and spends the wallet in its current currency. No currency conversion occurs.
Reconcile foreign wallets before attempting to downgrade to a single wallet.

The optional wizard step builds two configuration sections, `Wallet` and `GiftCard`.
Each carries the shop currency that was active when the amounts were reviewed.
The API seeds `Settings.Wallet` and `Settings.GiftCard` from these sections on first
use. Subsequent changes are made in Settings Center → Wallet & gift cards. Restore
defaults reads the deployment configuration for the selected tab.

Both funding forms use the active checkout provider. Top-ups and withdrawals have
independent limits under `Wallet:TopUp` and `Wallet:Withdrawal`. Gift card limits
are under `GiftCard`. Leave minimum, maximum and presets null for currency defaults.
An empty presets list allows custom amounts only. Zero expiration months means
no expiry. Email delivery requires enabled SMTP settings.

After changing currency, review both tabs and save the new limits. The review
starts with fresh amounts. Existing gift cards can be redeemed only in their
original currency. Bank withdrawals remain available only for toman wallets.

### Configuration generation (Phase 7.1)

On the review page, generate the files after all required checks are ready. The
server stores an encrypted package in the current setup session. The preview expires with the session or process. Confirming database initialization saves a protected copy for deployment. No deployment files are overwritten.
An installer consumer must use ConfigurationStage.Current immediately before
applying it. A missing or changed draft requires regeneration.

- appsettings.Production.json overlays the backend defaults. Use a sanitized
  appsettings.json for releases. The shop inherits the example country (100),
  unit (Number) and theme (Light). Skipping shipping uses the wizard default
  for the selected currency. Skipped notifications, funding and payment
  providers remain inactive.
- .env.production assumes an HTTPS origin, /api forwarded without its prefix,
  /internal/auth for NextAuth and the API listening at http://127.0.0.1:5000.
  Public Next.js variables must be present at build time.
- installation.seed.json contains administrator contact details, database
  creation intent, product options, shop contact, time zone, logo and optional
  sender details. Administrator passwords stay in the protected wizard draft.

The database connection uses the verified account. Database initialization applies migrations and creates the first account. Provisioning a separate runtime role and activating the generated configuration are still pending. Never publish these files as static assets.

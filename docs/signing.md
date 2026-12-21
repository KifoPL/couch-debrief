# Code signing

Unsigned builds make Windows SmartScreen show a full-screen warning on first run. CI signs every exe, the installer and the
portable zip's contents with [Azure Trusted Signing](https://learn.microsoft.com/azure/trusted-signing/) through Velopack
(`vpk pack --azureTrustedSignFile`) as soon as the repository variables below exist. Until then builds stay unsigned and
the site and release notes keep the "More info, then Run anyway" note.

Azure Trusted Signing is now called Azure Artifact Signing; the tooling still uses the old name. It costs about
USD 9.99 a month (Basic). Public Trust is open to organizations in the EU (among others) but to individual developers only
in the USA and Canada, so from Poland it needs a registered business. Signing does not remove SmartScreen at once: the
warning fades as the signed publisher builds reputation.

## One-time setup (owner)

1. In the Azure subscription, register the `Microsoft.CodeSigning` resource provider, then create a Trusted Signing account and a **Public Trust** certificate profile, and finish identity validation.
2. Create an app registration with a federated credential for this repository (GitHub Actions OIDC, subject
   `repo:KifoPL/couch-debrief:ref:refs/heads/develop` and one for tags `repo:KifoPL/couch-debrief:ref:refs/tags/*`), and give it the
   **Trusted Signing Certificate Profile Signer** role on the account.
3. Add these repository **variables** (Settings, Secrets and variables, Actions, Variables). None of them is a secret:

| Variable | Example |
|---|---|
| `TRUSTED_SIGNING_ENDPOINT` | `https://weu.codesigning.azure.net/` |
| `TRUSTED_SIGNING_ACCOUNT` | `couch-debrief` |
| `TRUSTED_SIGNING_PROFILE` | `couch-debrief-public` |
| `AZURE_CLIENT_ID` | app registration's client id |
| `AZURE_TENANT_ID` | tenant id |
| `AZURE_SUBSCRIPTION_ID` | subscription id |

4. Push to develop and check that `Couch Debrief.exe` in the dev build shows the publisher under Properties, Digital Signatures.
5. Drop the SmartScreen note from `site/index.html`, `README.md` and the release notes in `.github/workflows/ci.yml`.

An alternative for open-source projects is [SignPath Foundation](https://signpath.org/), free once the repository is public;
it signs through its own GitHub action instead of vpk's Azure step.

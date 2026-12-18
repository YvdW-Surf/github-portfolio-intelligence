# GitHub token setup

The application reads organisation data with a **personal access token (classic)**. This is separate from [sign-in](AUTHENTICATION.md).

## 1. Create the token

1. On GitHub, open **Settings > Developer settings > Personal access tokens > Tokens (classic)**.
2. Select **Generate new token (classic)** and give it a recognisable name.
3. Choose an expiry date, for example 90 days.
4. Select these scopes and nothing else:

| Scope | Needed for |
|---|---|
| `repo` | Private repositories. If you only need public ones, leave it out |
| `read:org` | The list of your organisations |
| `read:project` | Project boards |

5. If an organisation uses single sign-on, select **Configure SSO** next to the token and authorise that organisation.

## 2. Add it to the application

Put the token in `.env`:

```text
PORTFOLIO_GITHUB_TOKEN=...
```

Then restart:

```powershell
docker compose up --wait
```

## 3. Connect organisations

1. Open **Organisations**. The page shows which account the token belongs to, when it expires and whether a scope is missing.
2. Select **Connect** for each organisation you want to include.
3. Open **Users** and give people access, including yourself.
4. Select **Sync now**. The first run takes a few minutes.

Turn off **Counts in portfolio totals** for test organisations. They stay visible, but do not change the totals.

## What to know about this token

- **It can also change things.** GitHub has no read-only scope for private repositories. The application only reads, but anyone who gets the token could change whatever its owner can. Keep it in `.env` only, and revoke it on GitHub if it may have leaked.
- **It sees what its owner sees.** Repositories and projects the owner cannot open are missing, and GitHub does not say so.
- **It depends on one person.** Synchronisation stops when the token expires or its owner loses access. Collected data stays.
- **Its hourly limits are shared** with everything else its owner does on GitHub. The application stops at 90% and waits for the next hour.

Before others depend on the application, consider a separate account with read access, or a [GitHub App](GITHUB_APP_SETUP.md). Only the part that supplies the token would need to change: `IGitHubTokenSource`.

## Problems

| Message | What to do |
|---|---|
| No GitHub token is configured | Add it to `.env` and restart |
| GitHub answered 401 | The token is wrong, expired or revoked. Create a new one |
| An organisation is not offered | The owner is not a member, `read:org` is missing, or the organisation blocks classic tokens |
| Projects or private repositories are missing | Check the scopes, the single sign-on authorisation and the owner's own access |

# Sign-in and user access

Signing in uses a GitHub **OAuth app**. It only tells the application who someone is. Reading organisation data uses a separate [personal access token](GITHUB_TOKEN_SETUP.md).

## Register the OAuth app

1. On GitHub, open **Settings > Developer settings > OAuth Apps > New OAuth app**. To share ownership, do this in an organisation's settings instead.
2. Fill in:

| Field | Value |
|---|---|
| Application name | GitHub Portfolio & Flow Intelligence |
| Homepage URL | `http://localhost:5080`, or your own address |
| Authorization callback URL | `http://localhost:5080/auth/callback`, or your own address followed by `/auth/callback` |

3. Select **Register application**, then **Generate a new client secret**.
4. Put these in `.env`:

```text
GITHUB_CLIENT_ID=the client ID
GITHUB_CLIENT_SECRET=the client secret
FIRST_ADMINISTRATOR=your GitHub username
```

5. Apply the change:

```powershell
docker compose up --wait
```

The application asks GitHub for no permissions beyond the public profile, and it drops the GitHub token straight after sign-in.

## Give people access

Nobody can sign in until they are on the user list. The exception is `FIRST_ADMINISTRATOR`, who becomes administrator at the first sign-in, as long as there is no administrator yet.

Administrators add people under **Users**. Two things decide what someone can do:

| | Decides |
|---|---|
| **Role** | What they may do: Viewer, Editor or Administrator |
| **Organisation access** | What they may see: nothing, public data, or public and private data |

- Administrators also need organisation access to see data. They can give it to themselves, and the audit log records it.
- A changed role, or removed access, applies at the next request.
- Access does not follow GitHub. When someone leaves, clear **May sign in**.
- There is always at least one active administrator.

A session ends after 12 hours without use.

## Problems

| Message | Cause |
|---|---|
| Sign-in is not set up yet | The client ID or secret is empty in `.env` |
| This GitHub account has no access | The person is not on the user list, or may not sign in |
| Signing in did not work | Sign-in was cancelled, or the secret is wrong |
| GitHub says the redirect URI is not valid | The callback URL does not match `PUBLIC_URL` |

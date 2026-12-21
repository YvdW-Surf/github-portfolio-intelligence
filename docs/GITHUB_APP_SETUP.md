# GitHub App setup

**Not used at the moment.** The application reads GitHub with a [personal access token](GITHUB_TOKEN_SETUP.md). A GitHub App is the better choice once others depend on the application: it is read-only, does not depend on one person and sees everything the owners allow. This guide prepares for that step; the application itself does not support an App yet.

## 1. Register the App

1. Open **Settings > Developer settings > GitHub Apps > New GitHub App**.
2. Choose a name and enter any homepage URL.
3. Under **Webhook**, clear **Active**.
4. Choose these permissions, all **Read-only**:

| Section | Permission |
|---|---|
| Repository | Actions |
| Repository | Contents |
| Repository | Issues |
| Repository | Metadata (selected automatically) |
| Repository | Pull requests |
| Organization | Projects |

5. Under **Where can this GitHub App be installed?**, choose **Any account**. Otherwise it cannot be installed on several organisations. Others can then install it too, but that gives them no access to this application or its data.
6. Select **Create GitHub App** and note the **App ID**.
7. Select **Generate a private key**. Keep the downloaded `.pem` file outside this repository.

## 2. Install it

1. Select **Install App** and choose an organisation. Start with a test organisation you own.
2. Choose **All repositories**, or private planning repositories may be missing.

You can only install it directly on organisations you own. Elsewhere GitHub sends a request to the owners. A text you can send them:

> I would like to install a GitHub App that shows our projects, tickets and CI state in one overview. It has read-only access to repository contents, issues, pull requests, Actions and projects. It cannot change anything.

GitHub has no narrower permission than **Contents** for reading commits and releases, so the App could technically read source code. The application does not do so.

## 3. Check access

Use your own App ID and the path to the key:

```powershell
node tools/github-app-check.mjs 123456 C:\keys\portfolio.private-key.pem
```

This checks permissions, repositories, projects, archived board items and status history for each organisation. Every line should start with `OK`.

| Result | What to do |
|---|---|
| Integration not found | Check the App ID |
| A JSON web token could not be decoded | The key belongs to another App |
| A permission is missing | Add it to the App, then approve the change in each organisation |
| `status changes read: 0` | Move a card on a project board in that organisation and run the check again |

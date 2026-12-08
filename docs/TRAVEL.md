# Coding from your phone with Travel Mode

Open **Travel Mode** from **All pages**, or tap the Travel Mode button when the panel says **PC not connected**. On Android
you can use it before pairing a computer. Enter a GitHub repository as `owner/repository` or paste its GitHub URL, then
tap **Save**. Cloud sessions and pushes need internet access and the relevant ChatGPT or GitHub account permissions.
The services work while your laptop is turned off.

## Start a Codex task

Tap **Open Codex Cloud**, sign in to ChatGPT, and select your connected GitHub repository. For the first task, connect
GitHub and give Codex access to the repository. You can review the diff and open a pull request from the task. You can
also open Codex in the ChatGPT mobile app and choose a cloud environment. [Codex Cloud documentation](https://learn.chatgpt.com/docs/cloud)

## Edit and push from the phone

Tap **Edit & push** to open the lightweight GitHub editor. Create or select a branch, make your changes, and open
**Source Control**. Stage the files, enter a commit message, and tap **Commit & Push**. If you need a terminal or want to
test changes before pushing, use **Open Codespace**. [GitHub web editor documentation](https://docs.github.com/en/codespaces/the-githubdev-web-based-editor)

## Run Codex CLI and Git in the same workspace

1. Open **Open Codespace** to create or resume a GitHub Codespace. Create a branch for your changes.
2. Open **Terminal → New Terminal**. PhoneBox's dev container installs the Codex CLI when it starts on a branch
   containing `.devcontainer/devcontainer.json`. In other repositories, run `npm install -g @openai/codex` there if
   `codex` is missing.
3. Enable device code login in ChatGPT security settings or your organization's workspace permissions. Run
   `codex login --device-auth`, follow the sign-in instructions, then run `codex` in the terminal.
   [Codex authentication](https://learn.chatgpt.com/docs/auth#login-on-headless-devices)
4. Review and test the changes. Use **Source Control → Commit & Push**, or stage the chosen files in the terminal,
   run `git commit`, then run `git push -u origin HEAD`. GitHub uses your Codespaces Git credentials and applies the
   repository's access and branch rules. [Codespaces source control](https://docs.github.com/en/codespaces/developing-in-a-codespace/using-source-control-in-your-codespace)

## Review work and prepare for gaps in service

- Open **Pull requests** to review or merge changes and **Builds & checks** to see GitHub Actions runs. Where the
  repository's workflow publishes build artifacts, you can download them from the run.
- Write a prompt or notes under **Offline task draft**. PhoneBox saves the text on the device as you type. Use
  **Copy draft** and paste it into Codex when you're back online.
- Try both sign-ins and push the changes you need before leaving. Cloud workspaces check out branches from GitHub.

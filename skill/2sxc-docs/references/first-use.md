# First use in a 2sxc app: refresh checklist

Every 2sxc project also runs in a remote environment (staging or production), and that copy is the source of truth. The app's `App_Data` and `AppCode` folders describe it fully: content types, the App-State, and the Copilot-generated typed models, Razor base class and Web API base class. A local copy is only trustworthy after it was regenerated remotely and then copied down.

Only the human can do this. You can't click in the 2sxc Admin UI, and you can't reach the remote server. Never say these steps were done unless the human confirms them.

## Give the human this checklist

Copy it as is, with the app name filled in:

> **Refresh `<AppName>` before I write code for it.** In the remote site's 2sxc Admin for this app, with all defaults:
>
> 1. **Data → Copilot**: click **Generate Code**.
> 2. **Views → Copilot**: click **Generate Code**.
> 3. **Web API → Copilot**: click **Generate Code**.
> 4. **Import/Export → App-State Git Sync**: click **Save State**.
> 5. Copy both remote folders to the same place in this project, replacing the local ones:
>    - `/2sxc/<AppName>/App_Data`
>    - `/2sxc/<AppName>/AppCode`
>
> Tell me when it's done, or say "use what's there" to skip.

Why this order: Generate Code writes `AppCode`, and Save State writes `App_Data/app.xml`. Saving the state last means both folders describe the same moment. Copying before these steps brings down stale files.

## Where the app lives

- DNN: `[WebRoot]/Portals/<n>/2sxc/<AppName>/`, for example `Portals/0/2sxc/MyApp/`.
- Oqtane: `[WebRoot]/Content/Tenants/<t>/Sites/<s>/2sxc/<AppName>/`.
- If you're unsure which folder is the app, ask. The app root is the folder that holds the views (`*.cshtml`), `AppCode/` and `App_Data/`.

## After the human confirms

Run `app-summary.cs` again (see SKILL.md). `STATUS 0` or `10` means continue. If it still reports `20` or `21`, show the human what it printed.

## What the script checks

- **20:** `App_Data/app.xml`, `AppCode/`, or generated `Data/*.Generated.cs` is missing.
- **21:**
  - App-State was saved before the last Data or Views Generate Code.
  - Or a generator never ran: `AppCode/code-generator.log` lists Data and Views runs. Web API leaves no log line; it's detected by `AppCode/Api/*.Generated.cs`.
  - Only reported when the summary has to be rebuilt.
- Generated `.cs` files are often git-ignored in project repos, so a fresh clone may have none. That is a normal reason for exit 20.

# Connect your Google Calendar to Wideska

## Start Wideska

Run the portable Windows x64 `Wideska.exe`. The self-contained build includes the .NET runtime; no separate .NET installation is required. The first launch shows the Google connection screen.

In a configured public build, select **Connect Google Calendar**, choose your Google account in the browser and grant access. No JSON or Google Cloud project is needed for normal use. Your calendars do not need to be public.

A source build without shared application configuration displays a setup notice. Its advanced JSON option remains available. Maintainers enable public sign-in using [the release setup guide](GOOGLE_SIGN_IN_RELEASE.md).

## Optional: use your own Google OAuth client

1. Open [Google Cloud Console](https://console.cloud.google.com/), create or select a project, and enable **Google Calendar API** in **APIs & Services > Library**.
2. Open **Google Auth platform** and configure **Branding** and **Audience**. If the application is in testing mode, add the Google account you will connect as a test user. Organization accounts may require administrator approval.
3. In **Clients**, create a client with application type **Desktop app** and download its JSON file. Web app and service account credentials will not work.

## Connect with your own JSON

1. In Wideska, expand **Advanced connection**, select **Import Google OAuth file** and choose the downloaded JSON.
2. Select **Connect Google Calendar** and finish sign-in and consent in your browser. Wideska requests calendar read access and event write access. Return to the widget after authorization.
3. Right-click the Wideska tray icon and select **Settings / Google sign-in**.
4. Select the calendars to display and the calendar used for the time zone. Select **Done** to save.

Events synchronize automatically every minute. Reading calendars does not require write permission.

## Schedule a local task

1. Drag a task card onto a highlighted hourly slot in a day or week view.
2. If your existing session is read-only, Google consent opens automatically.
   Grant event write access once; the pending drop completes after authorization.

Wideska creates a calendar event, not a Google Tasks item, because Google Tasks
cannot store a scheduled time. Only the title is copied into a one-hour event in
the writable **Personal** calendar. The task remains in its current local column.
The time uses the calendar grid's selected time zone. Month and year views do not
accept timed drops. If a request fails after reaching Google, retrying the same
task on the same slot reuses its event identifier to avoid
duplicates.

Drag a timed event to another hourly slot to move it in Google while preserving
its duration and calendar. A recurring event drag changes only that occurrence.
All-day events cannot be dropped into hourly slots. Dragging an event into a task
widget copies its title and description into that column without deleting the
original event. Matrix quadrants still accept at most five tasks.

## Troubleshooting and account changes

- If access is denied, check that the Calendar API is enabled in the same project as the Desktop OAuth client and that your account is a test user when the project is in testing mode.
- If consent expires or is revoked, reconnect through the tray settings. Testing-mode applications may require repeated authorization.
- If a calendar is missing, verify it is available to the connected Google account and enabled in Wideska settings.
- To change accounts, select **Disconnect Google account**, then connect the new account.

Keep the OAuth JSON private. Do not commit it or upload it to GitHub. Wideska stores imported configuration, tokens and cached events encrypted for your Windows user under `%LOCALAPPDATA%\Wideska`.

## Update Wideska

Choose **Exit Wideska** from the tray before replacing the executable. Your local settings remain available for the next launch.

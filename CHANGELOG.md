# Changelog

## 0.7.1 - 2026-12-31

- Preserve a registered per-user installation when running a temporary build.
- Repair missing startup paths when Wideska starts from a new location. Apply the saved Windows startup preference before connecting to Google.
- Install the standalone executable under `%LOCALAPPDATA%\Programs\Wideska` and launch it there once for a stable startup path. Existing settings, tasks and Google sessions are preserved.

## 0.7.0 - 2026-12-17

- Keep widget headers within monitor work areas after startup and display changes.
- Resize widgets from their outer edges. Remove corner grips and outer outlines.
- Soften the desktop background with a shared cache of static wallpaper images. A zero tint keeps the background transparent.
- Refresh calendar navigation, theme contrast, task cards and the task editor.
- Preserve matrix cell backgrounds after dragging tasks and hide the trash action when Completed is empty.
- Fade controls, task cards and calendar overlays in and out. Respect Windows animation preferences.
- Support an optional application OAuth client for configured builds. This release requires a personal Google Desktop OAuth client on first use. Existing connections remain compatible.

## 0.6.0 - 2026-12-11

- Replace four priority choices with independent Important/Not Important and Urgent/Not Urgent switches. New tasks default to Important and Urgent with an exact 48-hour deadline.
- Focus the title when the editor opens and save a title-only task with Enter. Place the deadline above the description and start its date picker week on Monday.
- Synchronize deadline dates and priority selection in both directions. Keep exact generated 48/72-hour, 7-day and 31-day deadlines when saving or editing text.
- Classify matrix tasks by remaining time: up to 48 hours, over 48 through 72 hours, over 72 hours through 7 days, and over 7 days. Preserve deadlines during automatic moves and respect quadrant capacity, including exchanges between full quadrants.
- Sort Important and Urgent tasks by deadline, with expired tasks first. Stop expired countdowns at zero. Show full localized day units from 72 hours remaining, switching to hours, minutes and seconds below that threshold.
- Remove dates from task cards and planning-range captions from matrix headings. Simplify Backlog and Completed frames and remove the Backlog subtitle.
- Add a vector trash button to clear completed tasks without touching active tasks; disable it for an empty list.
- Fix blank calendar-format selection after loading saved settings and preserve selection when changing languages.
- Expand synthetic task, persistence, keyboard, date-selection and calendar-startup regression coverage.
- Add foreground-window and user-input diagnostics to the timing-sensitive idle-return focus assertion; an initial release-test failure was not reproduced in the subsequent full run.

Existing encrypted tasks, settings and custom Google Desktop OAuth clients remain compatible. Google connection still uses each user's own OAuth configuration; no shared public OAuth client is included.

## 0.5.1 - 2026-12-06

- Remove colored matrix heading highlights and task-count badges while retaining the five-task limit.
- Enlarge matrix headings and center empty drop hints in Matrix, Backlog and Completed fields.
- Match Important and Urgent cards to the calendar pink; keep countdown and date badges in their task's hue at every urgency level, with readable contrast.
- Place the event time zone beside the time range and omit city names and redundant zeros: UTC+3, UTC+5:30 or UTC.
- Extend contrast and time-zone regression checks, including daylight-saving and fractional-hour offsets.

Existing settings, encrypted tasks and OAuth configuration remain compatible.

## 0.5.0 - 2026-12-05

- Resize writable timed events by dragging their bottom edge in 15-minute steps. Preview the new height and end time before sending one Google Calendar update on release; retain the event start and cancel on lost capture.
- Choose task priority with four labeled toggle buttons showing the 2, 3, 7 and 31-day horizons. No selection means Backlog; selecting the active button again clears it. Keep drafts open if the destination fills while editing.
- Keep task creation in Backlog with a transparent Add task button; remove creation controls from the matrix cells and center.
- Show remaining time and a bold deadline date on one row.
- Unify 24-pixel widget corners and clipping, with 12-pixel inset panels, 8-pixel cards/controls, 4-pixel badges and consistent nested spacing.
- Add a vivid priority palette with dark ink and checked WCAG AA text contrast, including hover and deadline badges. Preserve quiet Sleep events and readable past-event text.
- Display background tint as a percentage with one-percent slider steps over the existing 0-85% range.
- Expand keyboard, priority selection, contrast, resize interaction and synthetic Google API regression coverage.

Existing OAuth clients, encrypted tasks and settings remain compatible. Optional physical-mouse drag diagnostics remain timing-sensitive; core checks use synthetic calendars and do not modify personal accounts.

## 0.4.0 - 2026-12-02

- Split the planner into independent Matrix, Backlog and Completed desktop windows, shown together by default with individually saved positions and sizes.
- Improve cross-window dragging with a floating, cursor-following preview, vivid drop highlights and smooth destination colors; retain the size of calendar events while dragging.
- Schedule task titles as one-hour events in the writable Personal calendar by dropping onto hourly slots. Request Google write consent automatically when needed and avoid duplicate events on same-slot retries.
- Move timed calendar events between hourly slots while preserving their duration and calendar; modify only the selected occurrence of recurring events. Copy events into task widgets without deleting the original event.
- Start persistent task countdowns using quadrant maxima of 2, 3, 7 and 31 days, respecting explicit deadlines. Automatically promote nonurgent tasks at two days remaining without resetting their deadline or exceeding quadrant capacity.
- Give approaching deadlines warm-to-red badges and overdue timers high-contrast dark red badges without blinking or continuous animation.
- Place the large Add task button after the Backlog list, refine shared controls and spacing, and display readable language and time-zone selector labels.
- Increase the task editor height, remove the redundant No deadline button, and support Enter to save a title, Ctrl+Enter to save from any field and Escape to cancel.
- Extend synthetic API, persistence, timer, keyboard and layout regression coverage. Mouse-driven cross-window tests remain opt-in and timing-sensitive.

Existing settings and encrypted task data remain compatible. Older Google sessions request additional event-write permission on their first calendar drop.

## 0.3.0 - 2026-11-29

- Add an independent, transparent Eisenhower task matrix that opens with the calendar and can be hidden or restored separately from the tray.
- Capture tasks in Backlog, drag them into four priority quadrants and move completed work into Done. Limit each quadrant to five tasks without removing existing saved tasks above the limit.
- Create, edit and delete tasks with encrypted local persistence; retain titles, multiline descriptions and optional deadline dates across restarts.
- Open editable details with a card click and show deadlines on cards. Theme the date picker, calendar navigation, weekday headings and month selector to match Wideska.
- Add a cursor-following drag preview, subtle card scaling and darkening, smooth drop-target highlights and larger task action buttons.
- Refine matrix headings, spacing, deadline badges and capacity indicators; preserve the calendar's transparency setting and remove the redundant header subtitle.
- Correct the task board's initial desktop rendering and restore it within the desktop layer without stealing focus.
- Add selective test suites and change-based test selection; keep screenshots and resource stress diagnostics opt-in.

Task scheduling into Google Calendar and task synchronization across devices are not included. Existing calendar settings, OAuth credentials and local data paths remain compatible.

## 0.2.0 - 2026-11-28

- After ten seconds without widget input, gently return to today's schedule without taking focus; place current time one third down the time grid and retain two thirds for upcoming events.
- Pause automatic navigation while reading event details, editing settings or dragging; cancel it immediately on new input and return month/year views to the current period.
- Give event details a responsive 640-pixel reading width and retain description paragraphs, emphasis, lists and safe links using native WPF text instead of stripping HTML formatting.
- Keep only the date header's top corners rounded so its lower edge joins the calendar grid seamlessly.
- End the timeline at the final midnight label without trailing shaded space; use uniform one-pixel grid strokes at the current DPI.
- Keep hourly slots compact; show short-event titles and complete time ranges side by side when a second line does not fit.
- Narrow the live-time badge and left-align its monospaced clock so ticking seconds cannot shift the text.
- Remove the empty dark header corner above the time axis; give the date strip soft edges and subtle separators, and align the period heading with the timeline axis.
- Keep a stationary transparent input surface over empty calendar slots so wheel events cannot fall through to native scrolling during visual movement.
- Coalesce rapid period navigation into one follow-up carousel transition while retaining every requested date change; reuse clean snapshots instead of recapturing moving layers.
- Slide frozen calendar snapshots for period navigation and Show Today without animating the live calendar layout; retain the displayed composition during rapid navigation and release both snapshots on completion, hide or resize.
- Dim past calendar days and their events without blocking interaction; use the selected calendar time zone and preserve today's highlighting.
- Animate wheel scrolling through retained visual translation without arranging or redrawing the calendar each frame; commit the native offset only when movement finishes.
- Keep the sticky header, event hit targets and scrollbar aligned during movement; preserve native input when Windows animations are disabled.
- Animate Show Today with the same directional carousel used by period navigation, including horizontally hidden day columns.
- Use zero-padded 24-hour event times in both interface languages.
- Remove delayed half-hour snapping that caused a second movement after wheel scrolling.

## 0.1.1

- Enable Windows sign-in startup by default for new installations; existing explicit preferences remain configurable.
- Align calendar refresh requests and the minute indicator to wall-clock minute boundaries, without accumulated timer drift.
- Remove the separate periodic synchronization timer and retain cancellation and non-overlapping requests.

## 0.1.0

First downloadable Windows x64 release of Wideska.

- Transparent desktop calendar with day, three-day, workweek, week, month and year views.
- Google Calendar connection through a user-provided Desktop OAuth client, multiple calendars and automatic synchronization.
- Russian and English interface with system-language detection and a saved language preference.
- System tray controls, persistent geometry, resize/lock/fill modes and optional Windows startup.
- Refined date headers, highlighted current day, current-time marker with seconds, overlapping event cards and event details with clickable links.
- Sticky day/all-day headers, preserved scroll position, half-hour wheel snapping and a slim scrollbar.
- Responsive navigation and optional Show today action; annual mini-calendars hide dates outside their month.
- Storage, cancellation, memory-lifecycle and external-input hardening, with targeted regression coverage.

The portable executable includes the .NET runtime. A shared Google OAuth client is not bundled: see [Google Calendar setup](GOOGLE_CALENDAR_SETUP.md).

Release assets include `Wideska.exe`, a Windows x64 ZIP bundle, the setup guide, the audit report and SHA-256 checksums.

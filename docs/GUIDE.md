# MD301 Plus guide

New here? The [README](../README.md) has the download link and a quick start.

A lightweight **Windows action ring for the ASUS ProArt Mouse MD301 and other mice**. Tap one
mapped mouse button, then click one of eight shortcuts around the pointer.
An original dark-and-brass interface takes inspiration from the interaction
pattern of Logitech Actions Ring, without using Logitech software or assets.
Assign Back, Forward, or middle-click directly, or use the mouse manufacturer's
software to map another button to a key. The editor is centered on the ring: drag actions onto its eight circles,
swap positions by dragging, and choose the triggering button on a mouse guide.
Native Windows shortcuts and media keys are supported.
Every shortcut palette also includes **MD301 Plus settings**. Drag it onto a
ring position and save to open this app's Settings window from the ring.
The custom action editor offers **Open MD301 Plus settings** too; it needs
no executable path or command.

The native editor uses larger 11-point body text, higher-contrast secondary
labels, rounded buttons/fields/action cards, and visible keyboard-focus rings.
The mouse guide uses an original, softly realistic three-quarter illustration
based on the MD301's shape, including both scroll wheels, its thumb rest and the
slim side buttons. The DPI switch, wheel click and side buttons remain directly
selectable, with a highlight and caption for the chosen control. Longer ring labels wrap
instead of shrinking or hiding common action names.

## Install

Download **MD301Plus-Setup.exe** from the
[latest GitHub release](https://github.com/hvbqueiroz/MD301_Plus/releases/latest)
and run it. New versions are distributed through GitHub Releases.
Setup needs Windows 10 or 11 with .NET Framework 4.8, which is included in
Windows 10 version 1903 and later. It does not need administrator rights.
If you are switching from a Store copy, [uninstall it](#removing-the-store-app)
so you don't run two copies. Store and desktop copies keep separate settings.

- MD301 Plus installs for the current user in `%LOCALAPPDATA%\Programs\MD301 Plus`
  and adds **MD301 Plus** to the Start menu. The Start menu shortcut opens Settings.
- **Start MD301 Plus when I sign in to Windows** is selected by default. Run
  Settings and change **Start when I sign in to Windows** in the bottom bar to turn it on or off.
  This applies immediately, independently of **Save changes**. The checkbox
  reflects the existing startup entry. Installer upgrades preserve that preference
  unless you change the sign-in option in Setup.
  If Windows has disabled startup, use **Windows Startup settings** to enable
  MD301 Plus there. Store copies use that button instead of a checkbox, because
  Windows manages their startup task.
- To update, run the newer Setup. If MD301 Plus is running, Setup asks you to
  exit it from its tray menu first. Updating keeps your settings.
- The installer is not code-signed yet. Windows SmartScreen may warn about it,
  and [Smart App Control](#smart-app-control-blocked-md301-plus) may block it.
- Uninstall from **Settings > Apps > Installed apps**. Uninstalling removes the
  app, its Start menu shortcut, and its sign-in entry, but keeps your settings in
  `%LOCALAPPDATA%\MD301Plus` in case you reinstall. Delete that folder to remove
  them too.

### Check your version

Settings shows the running version in its top-right corner, for example
**Version 1.0.6**. The notification-area icon shows it too: point to the icon,
or right-click it to see the version at the top of its menu. A copy from the
Microsoft Store adds **(Microsoft Store)**. Partner Center and
**Settings > Apps > Installed apps** list a Store release with an extra `.0`, for
example `1.0.6.0`; that is the same release as **Version 1.0.6**.

### Removing the Store app

Open **Settings > Apps > Installed apps**, select **MD301 Plus**, and choose
**Uninstall**. Windows handles Store removal, including stopping the running app.
The app handles Windows shutdown requests without waiting for Settings edits to be
saved. Closing Settings is not the same as exiting the app; choosing **Exit** from
the tray asks before discarding unsaved edits.

Removal may take several seconds while Windows stops processes and cleans up the
package. Wait for the entry to disappear before retrying. To exit first, right-click
the app's notification-area icon and choose **Exit**. Do not manually delete or
change permissions on `C:\Program Files\WindowsApps`; Windows manages that directory.

If you also installed the GitHub installer, it is a separate installation. Uninstall
that copy as well rather than deleting its executable, so its Start menu and sign-in
entries are removed.

### Smart App Control blocked MD301 Plus

On Windows 11, **Smart App Control** may block `MD301Plus.exe` with the message
"Smart App Control blocked an app that may be unsafe" because Windows could not
verify its publisher. Smart App Control runs an app only when Microsoft's cloud
security service predicts that it is safe, or when the app has a valid signature
from a trusted certificate provider. MD301 Plus releases are not code-signed yet,
so Windows can block them even after you install them. The release checksums and
build provenance show where a file came from, but Smart App Control does not use
them.

Smart App Control has no per-app allow list. Reinstalling or using the portable
ZIP does not fix a signing block. If Windows requires a trusted signature, use
a signed build that meets your device's policy. On a managed PC, contact your
administrator if you think the block is unexpected.

To confirm that Smart App Control caused a block, open **Event Viewer >
Applications and Services Logs > Microsoft > Windows > CodeIntegrity >
Operational** and look for events 3033 or 3077 that name `MD301Plus.exe`.

## How it works

```text
Back / Forward / middle button ----------------+
                                                |
Other button -> Gear Link keyboard mapping -> F8 +-> Windows tray companion
                                                         |
                                             Eight-action ring at the pointer
                                                         |
                                         Windows / media key / app shortcut / launcher
```

**MD301 Plus runs the overlay on Windows**. Direct assignment needs no Gear Link.
Gear Link remains an optional way to configure buttons Windows cannot see.
The app does not flash firmware or change ASUS MD301 hardware settings.
Its battery gauge uses a read-only ASUS vendor query. It does not require an
ASUS SDK, Armoury Crate, Logi Options+, a browser tab, or administrator access.
The optional single-key F8 mapping avoids requiring an ASUS companion; modified
keyboard combinations in Gear Link may need one. Nothing is assigned until you
select or capture a trigger and save.

### Research and scope

- [ASUS's MD301 product page](https://www.asus.com/accessories/mice-and-mouse-pads/proart/proart-mouse-md301/)
  documents six programmable buttons and Gear Link customization.
- [The live Gear Link site](https://gearlink.asus.com/en) requires a USB cable
  or wireless receiver for setup, and explicitly permits switching to Bluetooth
  afterward.
- [ASUS's Gear Link guide](https://rog.asus.com/articles/guides/how-to-customize-your-rog-peripherals-with-gear-link--no-downloads-required/)
  documents button configuration, applying settings before closing the browser,
  and optional companion modules for more complex mappings/macros.
- The official MD301 device manifests for
  [USB](https://gearlink.asus.com/view/7381/manifest.json) and
  [receiver](https://gearlink.asus.com/view/7379/manifest.json) identify device page
  version **1.00.28**. Inspection of that page's published keyboard-assignment
  component confirms single-key mappings, while multi-key combinations are
  marked service-based and require a connected companion. This is why the
  optional Gear Link route recommends **F8**, not Ctrl+Alt+F8.
  The published button definitions explicitly name the below-scroll top button
  **DPISwitch**; the editor labels and highlights it as **DPI switch (below scroll)**.
- [Microsoft's virtual-key reference](https://learn.microsoft.com/en-us/windows/win32/inputdev/virtual-key-codes)
  documents the native volume, playback, browser, and launcher keys used by
  the app. Media controls are real Windows media keys, not guessed player shortcuts.
- [Logitech's introduction](https://support.logi.com/hc/en-us/articles/17859079887127-Introducing-Actions-Ring)
  describes a customizable on-screen overlay.
  Its [Actions Ring FAQ](https://support.logi.com/hc/en-us/articles/17859365804439-What-is-the-Actions-Ring-feature-in-Logi-Options)
  confirms eight primary bubbles, and the
  [Creative Console guide](https://support.logi.com/hc/en-us/articles/27046845711511-How-does-the-Action-Ring-work-with-the-MX-Creative-Console)
  documents clicking a bubble to launch an action.

These public pages and the published MD301 device-page bundle were reviewed on
October 28, 2026. No public ASUS API for adding an overlay to Gear Link was
found. **The device page was inspected, but a connected MD301's configuration
and hardware-generated hotkey have not been verified.** The integration uses
ordinary Windows keyboard input rather than assuming a proprietary protocol.

This version provides **one global ring** with eight editable keyboard shortcuts
or launch targets, plus Productivity, Media, and Windows presets.
Logitech plugins, app-specific profiles, folders, dial
adjustments, haptics, and hold-to-release selection are not implemented.

## Build from source

Requires Windows 10/11 with .NET Framework 4.8, or 4.8.1 on Windows ARM64.
No NuGet packages, Python, Node.js, or separate .NET SDK are required.

From Windows PowerShell in this checkout:

```powershell
.\build.ps1
.\bin\MD301Plus.exe
```

The compiler shipped with Windows .NET Framework produces a portable AnyCPU
application. Keep `MD301Plus.exe` and `MD301Plus.exe.config` together.
The build generates and embeds a multi-resolution mouse icon (16-256 pixels):
a minimal graphite MD301-inspired silhouette with its asymmetric thumb rest,
light outline, and brass scroll wheel. The executable, Settings window,
and notification-area icon share this artwork; no external icon file is needed
at runtime. The graphite-and-brass three-quarter mouse artwork is in
`src\Assets\MD301Icon.png`; `tools\New-AppIcon.ps1` generates the ICO frames and
Store logos from the same transparent source.
First launch opens Settings; afterward the app lives in the notification area.
Double-click its mouse icon, right-click it and choose **Settings...**, or open
**MD301 Plus** from the Start menu. The notification icon may be in Windows's
hidden-icons overflow.

```powershell
.\bin\MD301Plus.exe --settings
.\bin\MD301Plus.exe --preview
```

Preview is deliberately inert: choosing a bubble reports its command but does
not send keys or launch anything. Only one copy runs at a time. Starting
MD301 Plus again, from the Start menu or with any flags, opens Settings in the
running copy.

## Design your action ring

1. Choose **Everyday**, **Media**, or **Windows** in the shortcut palette on the
   right. Selecting a category changes the available actions, not your ring.
2. Drag an action onto any of the eight circles. It replaces that position only.
   Drag an existing circle onto another to swap their positions.
3. Click a position to select it. Click the center hub or **Edit action** to
   customize its label, shortcut/launcher, and icon. **+ Custom shortcut or app**
   creates a custom action at the selected position.
4. **Fill ring with this set** replaces all eight positions after confirmation.
   Otherwise, mix individual actions from different categories freely.
5. Click **Save changes**. The editor stays open so you can test the result.
   **Preview ring** is inert; closing with unsaved edits asks before discarding.

Keyboard alternatives: arrow keys select a ring position, Ctrl+arrow swaps it
with its neighbor, and Enter edits it. In the palette, Enter or double-click
assigns an action to the selected position. Ring positions, the edit hub, the
mouse guide, and palette actions expose named accessible actions as well.

## Logitech G305 X SUPERLIGHT

Select **Logitech G305 X SUPERLIGHT** at the top of Settings and choose
**DPI switch**. The Settings guide illustrates the white G305 X and identifies its
DPI button. Choose **Automatic** to use a detected G305 X when no compatible
MD301 is connected and switch back when the MD301 returns. G305 X detection does
not require a battery percentage. Legacy settings
without a model also use Automatic. Explicit model selections are preserved.
Existing ring actions remain unchanged.

1. Connect the mouse using its LIGHTSPEED receiver and open Logitech G HUB.
2. Choose a free function key from F1 through F11 in **Mapped key** (F8 is the
   default). Click **Pause for G HUB setup** so the saved trigger will not
   interfere with configuration.
3. In G HUB, select the G305 X SUPERLIGHT and the profile you use. Under
   **Assignments > Keys**, drag that same key onto the DPI button behind the
   scroll wheel. See [Logitech's assignment instructions](https://support.logi.com/hc/en-ch/articles/360023204494-G-HUB-Assign-keyboard-key-commands-and-reset-or-disable-buttons).
4. Return to MD301 Plus and click **Save changes**. Close Settings and press
   the mapped button to open the ring. If it does not work, verify the active
   G HUB profile and test whether the same key opens the ring from the keyboard.

This replaces DPI cycling on the mapped button. The key is a global Windows
hotkey, so it is also reserved on your keyboard; choose another if it conflicts.
If you change G HUB profiles, ensure the active profile has the mapping. Whether
the mapping works without G HUB running depends on the device and profile and
should be tested. Back, Forward, and wheel-click can instead be assigned directly,
but their normal action is consumed on all connected mice.

The battery gauge checks slot 1 of compatible C547 and C53F LIGHTSPEED receivers
and reads only a device identified as G305 X SUPERLIGHT. C547 has been tested; C53F is
listed by Logitech but has not been tested with the app. When multiple receivers
are connected, an unresponsive receiver or more than one identified G305 leaves
the gauge unavailable rather than guessing which mouse's battery to show.
MD301 Plus does not change Logitech firmware, button mappings, or G HUB profiles. Closing Settings
while setup is paused resumes the last saved ring.

## Assign the below-scroll DPI button

The small top button immediately below the main scroll wheel is the **DPI
switch**. It is not the scroll-wheel click and does not emit a normal Windows
mouse-button event until remapped.

1. On the left of the editor, choose **DPI switch (below scroll)**, or click the
   highlighted top button on the mouse guide.
2. Leave **Mapped key** as **F8**, or use another single key F1-F11 if F8 is
   reserved elsewhere. The instructions update to match the chosen key.
3. Click **Open Gear Link...**. The app temporarily pauses its trigger so it
   cannot intercept the key while you record the device mapping.
4. Connect the MD301 by USB or its 2.4 GHz receiver. In
   [Gear Link](https://gearlink.asus.com/en), select the MD301, select its DPI
   button, choose the keyboard assignment, and assign **F8 alone** (or your
   chosen key). Apply/save the mapping using Gear Link's controls.
5. Return to MD301 Plus and click **Save changes** to apply and resume the ring.
   Press the DPI switch. While the editor has focus, media and volume controls
   and the Spotify launcher still run, and the ring says **MEDIA ACTIVE**.
   Other actions remain preview-only so shortcuts are not sent to the editor.
   **Preview ring** is always inert.

This is an explicit DPI setup option, **not an automatic firmware remapper**.
The Gear Link step is required. If pressing F8 on the keyboard opens the ring
but the physical DPI switch still changes sensitivity, check the device profile
and assignment in Gear Link.

A persistent **RING PAUSED FOR SETUP** notice stays visible until saving or
resuming. If you close the editor without saving, the previous saved trigger
is resumed. If resuming fails, the app reports the error and leaves **Resume saved ring**
available in the tray.
The tray also offers **Resume saved ring**, including after a saved trigger could
not start. If another app owns the shortcut, release it there and retry, or save
a different shortcut.

The recommended single-key mapping needs no ASUS macro companion. Multi-key
Gear Link combinations may require one. After applying a device-side mapping,
ASUS says it can also work over Bluetooth and the Gear Link tab can be closed;
companion-dependent mappings may still require that companion to run.

## Assign a side button or wheel click directly

1. On the left, choose **Back**, **Forward**, or **Wheel click**. Alternatively,
   use **Detect side / wheel button** and press the desired button anywhere.
2. Click **Save changes**. The assignment is now active while MD301 Plus runs.
   The selected logical button's original click is consumed, so opening the
   ring does not also navigate Back/Forward or middle-click the active app.
3. Tap that button to open the ring; tap it again to close it. Choose
   **Not assigned** and save, or exit the tray app, to restore normal
   button behavior.

First launch is **unassigned**: no mouse button or keyboard shortcut is claimed
before you save an assignment. Left and right click cannot be assigned.
Changes, including detected buttons, remain inactive until Save changes.
Direct assignment applies to the matching button on **all connected mice**;
it does not rewrite the MD301's firmware or identify an individual device.

To scroll sideways, check **Hold Back or Forward to scroll sideways** at the
top of Settings and click **Save changes**. Hold either side button and roll
the wheel down to scroll left, or up to scroll right. This works independently
of the ring assignment on mice that send standard Windows Back and Forward
events. A side-button tap still navigates or opens the ring if assigned, but a
scroll gesture does neither. When this option is on, a hold without scrolling
becomes a tap on release; turn it off for apps that use side-button holds.
Replayed clicks and scrolling may not reach apps running as administrator.
The option is off by default. If your mouse's
companion software already remaps this gesture, use only one remapping.

The mouse must emit an ordinary Back (`XBUTTON1`), Forward (`XBUTTON2`), or
middle-button event. If Gear Link already remapped it to a key, restore its
normal mouse function there, or use the keyboard option below. ASUS-only buttons
such as DPI generally need that Gear Link route. Other remapping software can
also intercept a button before MD301 Plus.

## Other Gear Link keyboard mappings

1. Choose **Keyboard**, type the desired keyboard trigger, and save.
   F8 will be reserved globally, including on your physical keyboard.
   You can choose a different unused function key instead.
2. Use **Open Gear Link...** to pause the trigger while recording the key.
3. Connect the MD301 with its USB cable or 2.4 GHz receiver, not Bluetooth.
   Open [Gear Link](https://gearlink.asus.com/en) in a WebHID-capable browser
   such as Edge or Chrome. Connect and grant access to your mouse.
4. Open the MD301's button-assignment page. Select a spare side/top button,
   preserving normal primary click. Choose the keyboard assignment and assign
   **F8 alone**, without modifiers, a repeat macro, or a toggle.
   Exact control names depend on the device page and firmware.
5. Optional: if you prefer a modified trigger such as `Ctrl+Alt+F8`, set that
   same trigger in MD301 Plus and use Gear Link's combination-key assignment.
   The inspected MD301 page requires its ASUS companion service for multi-key
   mappings. Install a companion only through Gear Link's official controls
   if you choose this option. It is not needed for a single F8 key.
6. Apply/save the mapping using Gear Link's controls, return to MD301 Plus and
   save changes to resume. Try the keyboard trigger first, then the mouse button.
   Both must open the same ring.

After applying an ordinary device-side keyboard mapping, ASUS says settings
can also be used over Bluetooth and the Gear Link tab can be closed.
Mappings dependent on a companion may still require that companion to run.
This project does not automatically change your mouse's existing settings.

## Use and customize

Tap the mapped button to open the ring at the pointer, then click a bubble.
The app waits for buttons and trigger modifiers to be released before sending
the shortcut. The Productivity preset starts with these slots,
**clockwise from the top**:

| Slot | Action | Shortcut |
|---|---|---|
| 1 | Copy | Ctrl+C |
| 2 | Paste | Ctrl+V |
| 3 | Cut | Ctrl+X |
| 4 | Undo | Ctrl+Z |
| 5 | Redo | Ctrl+Y |
| 6 | Save | Ctrl+S |
| 7 | Task view | Win+Tab |
| 8 | Screenshot | Win+Shift+S |

Click anywhere in an action's slice of the ring, not only on its circle; a click
between two circles selects the nearer one. Press **1-8** (including the number
pad) to choose without clicking.
Press the mapped button again, Escape, right-click, or click the center/outside
to cancel. Canceling mouse clicks are consumed, so they cannot accidentally
click the document underneath. An unrelated key cancels the ring and passes
through normally. Changing foreground applications also dismisses the ring.
A second trigger within a quarter second of opening is treated as a bounce and
ignored, so a double-sent press cannot flash the ring closed.

The ring-first editor persists all eight positions and the button choice with
**Save changes**. Filling the ring with a category changes actions, not the
button assignment. Only DPI/keyboard-mode triggers need a matching Gear Link mapping.

### Keep the ring visible while gaming

Turn on **Keep action ring on top (gaming)** in Settings and select **Save changes**.
The option is off by default. The ring is already topmost when it opens; this
option also raises it again if another window covers it while it's open. It
doesn't take focus from the game or keep the live ring open after you switch apps.

Use **Borderless Windowed** or **Windowed** mode. A game in true exclusive
fullscreen may prevent Windows from displaying desktop overlays. Games can also
restrict shortcut or mouse input independently of whether the ring is visible.
If Windows reports that the ring is still mostly covered after raising it, the
ring closes rather than accepting a selection you can't see.

### Native media and Windows controls

Choose **Media** in the action palette for seven native Windows keys and a Spotify launcher:

| Action | Command |
|---|---|
| Play / pause | `MediaPlayPause` |
| Next track | `MediaNextTrack` |
| Previous track | `MediaPreviousTrack` |
| Volume up | `VolumeUp` |
| Volume down | `VolumeDown` |
| Mute | `VolumeMute` |
| Stop | `MediaStop` |
| Spotify | `spotify:` (`launch`) |

The first seven are normal `shortcut` actions without modifiers. They control Windows
volume and the active media session, rather than sending spacebar or a
player-specific shortcut to the foreground app. Playback needs a player that
handles Windows media keys. **Spotify** opens the installed Spotify app through
its registered `spotify:` URI, rather than Windows' default media player.
Spotify must be installed; a missing handler reports a launch error.
Existing unchanged **Media app** preset actions are upgraded on load without
moving ring positions or changing custom default-player shortcuts.
Volume changes by the normal Windows media-key increment per activation.
Aliases `PlayPause`, `NextTrack`, `PreviousTrack`, `PrevTrack`, `Mute`, `Stop`,
and `LaunchMedia` are also accepted. `MediaSelect` (alias `LaunchMedia`) remains
available for custom shortcuts that deliberately open Windows' default media app.

The **Windows** preset provides Task view (`Win+Tab`), Desktop (`Win+D`),
Explorer (`Win+E`), Settings (`Win+I`), Clipboard history (`Win+V`),
Emoji (`Win+Period`), Quick settings (`Win+A`), and Screenshot (`Win+Shift+S`).
Win+A opens Action Center on Windows 10. Normal Windows feature/enablement
requirements still apply, such as enabling clipboard history.

- `shortcut`: modifiers `Ctrl`, `Alt`, `Shift`, `Win` plus one letter, digit,
  function key F1-F24, or named key. Examples: `Ctrl+Shift+S`, `Win+E`,
  `Alt+Left`, `Ctrl+Plus`. Supported named keys are Enter, Tab, Space, Escape,
  Backspace, Delete, Insert, Home, End, PageUp, PageDown, Left, Up, Right, Down,
  Plus, Minus, Comma, Period, Slash, Backslash, LeftBracket, RightBracket.
  PrintScreen, Pause, CapsLock, NumLock, ScrollLock, the media keys above,
  BrowserBack, BrowserForward, BrowserRefresh, BrowserStop, BrowserSearch,
  BrowserFavorites, BrowserHome, LaunchMail, LaunchApp1, and LaunchApp2 are
  supported too. A keyboard-mode trigger needs a modifier or a single function key.
- `launch`: an absolute app/file/folder path such as
  `C:\Windows\System32\notepad.exe`, an HTTP(S) URL, or `spotify:` to open Spotify.
  There is no shell-command
  interpreter or separate command-line-arguments field. Use only trusted local
  files and shortcuts.

## Behavior, storage, and limits

- Triggers are system-wide, not restricted to the MD301. A direct assignment
  takes over that logical button on every mouse. In keyboard mode, any device
  emitting the chosen key can open the ring. Disable the assignment or exit
  MD301 Plus to restore the normal button/key behavior.
- The ring is a topmost **non-activating** native window. Shortcuts stay targeted
  at the application that was active when the ring opened. If that application
  closes or loses foreground status before delivery, the shortcut is canceled;
  the app never forces another window into focus. Volume and media keys are
  global, so they are still sent when another window comes to the front.
- Start, Search, and Task View are drawn above every app, including the ring.
  If one of them would hide the ring, MD301 Plus does not open it and shows a
  notification instead; close them and press the button again. Holding Shift,
  Ctrl, Alt, or Win while pressing a keyboard-mode trigger sends a different key
  combination, so the ring does not open.
- Placement follows the pointer's monitor, scales with its DPI, and stays inside
  its working area, including monitors with negative coordinates. Near a screen
  edge, the ring shifts inward without moving the pointer.
- A direct mouse assignment uses a lightweight mouse listener while active.
  Button capture temporarily listens for Back/Forward/middle clicks, without
  changing the saved assignment. Menu selection listeners run only while the
  ring is visible; keyboard-only mode has no persistent mouse listener.
  Low-level listeners have their own message-loop threads, so editing, saving,
  or opening an app cannot stall them. Input listener startup has a two-second
  deadline; shutdown releases hooks on their owning thread without waiting on
  the editor. A listener still stopping must finish before a replacement starts.
  Saving the current assignment or resuming/unlocking Windows refreshes the
  persistent mouse hook in the background without re-registering keyboard
  hotkeys. The ring and button-detection dialog keep input priority until
  they close. Saving with a healthy hook preserves in-progress gestures;
  sleep or session changes discard them because the listener may have missed
  a button release. If the listener thread has stopped,
  use **Resume saved ring** in the tray or save the assignment again.
  Number keys and Escape already held when the ring opens stay with the original
  app until released; only a fresh captured press/release selects an action.
  Application launches, Gear Link, and the Windows Startup settings link use an
  isolated STA helper process. Windows binds the helper to the tray process's lifetime before it can
  check the target or issue a shell request, so exiting or crashing MD301 Plus
  cannot leave a helper to launch an app later. Apps already launched are not
  terminated with the helper. A launch taking more than ten seconds stops that helper and reports
  an error, without queuing delayed launches. Windows may already have accepted
  the request, so check whether the target opened before trying again.
  There is no key history, telemetry, network service, or firmware modification.
  The desktop app changes the current user's sign-in entry when you use its startup checkbox.
  The installer adds the Start menu
  shortcut, the Installed apps entry, and the optional sign-in entry under
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`; uninstalling removes
  them. A launch action can open its configured URL
  through the user's default browser. The Microsoft Store version has no
  installer entries: Windows manages its Start menu entry, sign-in startup task,
  and uninstall (see [Microsoft Store package](#microsoft-store-package)).
- Settings are stored in `%LOCALAPPDATA%\MD301Plus\settings.json`. Saves are
  validated and atomically replace the file, keeping the previous saved settings
  in `settings.json.bak`. Invalid settings are never silently reset. At startup,
  a recovery window lets you restore a valid backup or use default actions;
  Cancel exits without changing the file. Recovery keeps the original bytes in
  a uniquely named `settings.json.damaged-*.json` file, preserves the existing
  backup, and leaves the trigger unassigned until you choose and save one.
  Reads retry short-lived file locks. If Windows continues to deny access,
  startup offers to retry without changing the saved file.
  Exit the app before
  manually editing the file. The `trigger` accepts `None`, `Mouse4`, `Mouse5`,
  `MiddleMouse`, or a keyboard shortcut; existing version-1 keyboard settings
  remain compatible. Optional `button` metadata remembers an explicit DPI or
  other keyboard-button choice without changing the existing version-1 format.
- Errors appear in a dialog or tray notification, with diagnostics in
  `%LOCALAPPDATA%\MD301Plus\app.log`. If a trigger is already taken, Settings
  opens so you can choose another one. Windows-reserved shortcuts may also fail.
  Do Not Disturb can hide tray notifications, so the log also records silent
  events: a ring closed because another app came to the front, a canceled
  action and why, an ignored repeated trigger, and a click delivered directly
  to the ring instead of through the menu listener. It records app process and window class
  names, never window titles. The log is capped at about 512 KB, plus one older
  copy (`app.log.old`).
- Launching another installed copy still opens Settings in the running instance
  to avoid duplicate global listeners. If its build, installation path, or Store
  identity differs, a notice explains which copy is running and how to switch.
  Older copies without build identification are explicitly marked unidentified.
  Battery access and driver errors are reported as failed reads, not as a sleeping
  mouse; an inaccessible collection is discarded and other compatible collections
  are tried before reporting failure. Repeated failures are logged once until the
  connection recovers.
- Elevated applications, UAC/secure desktops, games, and apps that reject
  simulated input can block shortcuts. The app does not bypass these boundaries.
  Windows accepting injected keys does not guarantee that a particular app
  supports the assigned command.
- A selected action is canceled after two seconds if keyboard modifiers or the
  trigger button remain held. Release them and try again.
- The circle around the ring is the selected mouse's battery gauge. It fills clockwise from
  12 o'clock and is green above 20%, amber from 11-20%, and red at 10% or lower.
  MD301 Plus reads the level when the ring, Preview, or Settings opens, and
  every five minutes while it runs. For the MD301 it sends only the read-only
  ASUS battery query (`0x12 0x07`) to its vendor HID interface (tested with the ASUS
  USB receiver); it never sends commands that change mouse settings.
  A sleeping or unresponsive MD301 keeps only its last-known reading, shown
  with an asterisk and a muted gauge. G305 readings are cleared instead, to
  avoid displaying a different mouse's battery after a receiver change.
  A reading is also marked stale after ten
  minutes without a successful update. Hover over the gauge, in either the
  editor or the live ring, for the status and last successful update time.
  Read errors are reported separately from an absent compatible receiver.
  If no MD301 connection is found, for example
  with the receiver unplugged, the gauge is empty and shows **--**.
  The G305 reader uses read-only HID++ device-name and battery queries on
  compatible C547 and C53F receivers. Other mice can use the shortcut ring, but
  their battery levels are not guessed.

## Development

```powershell
.\build.ps1 -Test
```

For the focused input, launcher, battery, and lifecycle regressions:

```powershell
.\build.ps1 -Test -TestScope Reliability
```

The default `-Test` command still runs the entire suite.

To build while the current executable is running:

```powershell
.\build.ps1 -OutputDirectory 'bin\preview' -Test
```

The dependency-free suite checks eight-slot configuration and persistence,
shortcut event ordering, Windows input ABI layout, DPI/monitor-edge hit testing,
actual ring-editor controls, nonce-protected drag/drop and position swapping,
DPI selection persistence, native mouse-button capture/consumption,
media key codes and real SendInput delivery, native hotkey registration/conflicts,
transactional settings/binding rollback, full tray startup/shutdown, the version
shown in Settings and the tray, and a real non-activating overlay.
Stability regressions also cover concurrent logging, backup/recovery failures,
palette Enter routing, native hooks during a UI stall, cross-thread menu
dispatch, keyboard release ownership, bounded startup/cleanup, terminated launch
helpers and recovery, shutdown cancellation, Store launch isolation, running-copy
identification, partial input delivery and modifier cleanup, and battery
freshness/reconnects and uptime rollover.
The native stall check uses paired one-pixel mouse moves without clicks or
scrolls. The suite briefly
displays inert settings and ring windows,
without sending shortcuts to the user's applications. Rendered previews are written to
`bin\ring-preview.png`, `bin\media-ring-preview.png`, `bin\settings-preview.png`,
`bin\settings-compact-preview.png`, `bin\mouse-guide-preview.png`, and
`bin\action-dialog-preview.png`.

The native smoke test checks dispatch of a Windows hotkey message; it does not
claim to exercise ASUS hardware. Injected media events are intercepted by a
test-only monitor before changing the user's volume/playback.
Confirm the saved button assignment with the physical mouse. For Gear Link
mode, also compare the keyboard trigger with the mapped mouse button.

### Installer and releases

`.\build.ps1 -Installer` also builds `bin\MD301Plus-Setup.exe` with
[Inno Setup](https://jrsoftware.org/isinfo.php) 6.5.2 or later. The build finds
`ISCC.exe` on `PATH` or in the default Inno Setup folders; otherwise pass
`-InnoSetupCompiler` with its path. The setup script is
`installer\MD301Plus.iss`, and the version comes from `src\AssemblyInfo.cs`.

For a signed build, use a publicly trusted code-signing certificate and an
[Inno Setup sign command](https://jrsoftware.org/ishelp/topic_setup_signtool.htm).
For example, with SignTool on `PATH` and the certificate in your Windows
personal certificate store, replace `CERTIFICATE_THUMBPRINT` below:

```powershell
.\build.ps1 -Installer -InnoSetupSignCommand 'signtool.exe sign /sha1 CERTIFICATE_THUMBPRINT /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $f'
```

Inno Setup signs the app, Setup, the temporary Setup executable, and the
uninstaller. Signing only the finished `MD301Plus-Setup.exe` leaves the
temporary executable unsigned. Keep credentials out of the sign command;
use your signer's own authentication. The GitHub workflow remains unsigned
until an authorized signer is configured.

```powershell
.\tests\Installer.Tests.ps1 -Setup bin\MD301Plus-Setup.exe
```

This end-to-end test installs, updates, and uninstalls MD301 Plus for the
current user. It checks the Start menu shortcut, sign-in entry, Installed apps
entry, second-launch Settings handoff, and that Setup will not replace a running
copy. Because it changes your user profile, it refuses to run while MD301 Plus
is installed or running. GitHub Actions runs it, with the unit tests, for every
pull request.

### Microsoft Store package

Each new GitHub release includes a versioned MSIX for manual upload to
Microsoft Partner Center. Future release PRs can also submit the tested MSIX
and listing changes automatically, once Store publishing is enabled below.
`.\build.ps1 -Package` builds `bin\MD301Plus.msix` from
`packaging\AppxManifest.xml` and Store logos generated by
`tools\New-AppIcon.ps1`. It needs `MakeAppx.exe` from the
[Windows SDK](https://developer.microsoft.com/windows/downloads/windows-sdk/).
The build finds it on `PATH` or in the default Windows Kits folder; otherwise
pass `-MakeAppx` with its path. The package version is `AssemblyFileVersion` in
`src\AssemblyInfo.cs`, which must end in `.0`.

With `-PackageIdentityName`, `-PackagePublisher`, and
`-PackagePublisherDisplayName` set from Partner Center's **Product identity**
page, the build also keeps `bin\packages\MD301Plus-<package-version>.msix`.
This folder is ignored by Git. Each version is archived once; rebuilding the
same version updates `bin\MD301Plus.msix` but leaves its archive copy intact.
Without the identity values, the package is for local testing only. GitHub
Actions uses the repository variables `STORE_IDENTITY_NAME`, `STORE_PUBLISHER`,
and `STORE_PUBLISHER_DISPLAY_NAME` for the release copy.

Windows will not install the unsigned package directly; upload it in the
**Packages** section of an update submission on Partner Center.

#### Submit a Store update from a PR

1. In a release PR, bump all three versions in `src\AssemblyInfo.cs`, then add
   `store\release-notes\<app-version>.txt`. Use UTF-8 plain text, start with
   `Version <app-version>` on its own line, and keep the total under 1,500
   characters. Edit `src\Assets\MD301Icon.png` in the same PR if the artwork
   changes. CI generates the 300 x 300 Store listing icon from that source.
   To replace the English (United States) Store description, also add
   `store\descriptions\<app-version>.txt` (UTF-8 plain text, up to 10,000
   characters). Omit that file to keep the published description.
2. Merge only after **Build, test and package** passes. After a successful
   merged build on `main`, Actions submits the tested MSIX, English (United
   States) release notes, tile icon, and description if provided. A normal PR without a version bump,
   a PR check, or a release tag cannot trigger a submission. This starts with
   releases **after 1.3.2**; the existing 1.3.2 update stays manual. GitHub
   Releases still use tags independently of Store publishing.
3. Check the Actions summary. **Submitted** means certification started, not
   that the update is live. Microsoft publishes after a successful
   certification. Existing drafts or in-progress submissions are never
   overwritten. If a failure leaves a draft, inspect it in Partner Center
   before retrying. After resolving it, use **Actions > Build > Run workflow**
   on `main` with `store_action` set to `submit` to retry the current version.
   The workflow never submits the same or an older published version.

One-time setup: [associate an Entra app with Partner Center](https://learn.microsoft.com/en-us/windows/uwp/monetize/create-and-manage-submissions-using-windows-store-services#prerequisites)
and grant it the Partner Center **Manager** role. In GitHub **Settings >
Environments > microsoft-store**, restrict deployment to `main` and add
`STORE_TENANT_ID`, `STORE_CLIENT_ID`, and `STORE_CLIENT_SECRET` as environment
secrets. Do not put credentials in the repository. Protect `main` with required
pull requests and the **Build, test and package** check. Run **Build** on
`main` with `store_action` set to `check_access` to verify access and see any
pending submission without changing the app. Once that passes and the current
draft is resolved, set the repository Actions variable `STORE_AUTO_SUBMIT` to
`true`. Remove it or set it to `false` to disable submissions.

```powershell
.\tests\Package.Tests.ps1 -Package bin\MD301Plus.msix
```

This end-to-end test signs a copy with a temporary self-signed certificate,
installs it, checks that opening it from Start opens Settings and that a second
launch hands off to the running copy, and then removes the package and
certificate. It needs administrator rights and temporarily trusts that
certificate for the whole computer. The script refuses to run outside GitHub
Actions unless you pass `-Force`.

The Store version behaves slightly differently:

- Opening MD301 Plus from Start opens Settings. A startup task starts it in the
  notification area when you sign in, after you have opened it once. Turn that
  off in **Settings > Apps > Startup**.
- Settings and the diagnostic log that the Store version creates are kept in its
  private app-data folder, and Windows removes them when you uninstall it.
- Launch actions are opened through Explorer, so the apps they start use your
  normal app data instead of the Store version's private copy.
  If Explorer cannot open a target, MD301 Plus reports the failure instead of
  silently launching it with a different private profile. Retry when Explorer
  is available.
- The version in Settings and the tray menu ends with **(Microsoft Store)**.

### Portable download and verification

Each release includes `MD301Plus-Portable.zip`, which contains the app and its
configuration file. Extract it and double-click `MD301Plus.exe`; it runs in the
notification area until you exit it. Its settings are stored under your local
app-data folder, separately from the portable files.

The release also includes `MD301Plus-SHA256.txt`. To check the installer in
PowerShell, run `Get-FileHash .\MD301Plus-Setup.exe -Algorithm SHA256` and
compare the hash with the matching line in that file. Use the same command with
`MD301Plus-Portable.zip` to check the portable download. GitHub build provenance
can also be checked with `gh attestation verify .\MD301Plus-Setup.exe
--repo hvbqueiroz/MD301_Plus`. These checks show that the download matches the
published file and was built by the repository's GitHub Actions workflow; they
do not certify that software is free of bugs or prevent SmartScreen warnings or
Smart App Control blocks.

To publish a release:

1. In `src\AssemblyInfo.cs`, update all three version numbers, for example to
   `1.0.2.0`, `1.0.2.0`, and `1.0.2`. The app shows the last one in Settings and
   the tray, and the tests check that the other two match it with `.0` added.
2. Merge the change to `main`.
3. Tag that commit with the matching version and push the tag:
   `git tag v1.0.2` and then `git push origin v1.0.2`.

The workflow builds and tests the app, installer, and MSIX, creates the portable
ZIP and checksums, and attests their build provenance. Each release keeps the
installer, portable ZIP, versioned MSIX, and checksum file. README download links
point to the latest release.
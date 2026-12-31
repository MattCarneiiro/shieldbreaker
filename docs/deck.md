# Choose what the tablet shows

The tablet shows what you put on it and nothing else. If you only review code, it can be one button that fills the screen. You put it together on the PC, and the tablet has no button to change it.

## Put your screen together

Open the [Windows program](program.md). The pieces are at the left, and your tablet is drawn next to them.

1. Drag a piece onto the tablet. It shows there within about two seconds. There is nothing to save.
2. Drag it inside the tablet to move it. Drag it out to remove it.
3. Choose **Undo** to take back the last change.

An empty tablet also offers three starts: **Code**, **Music** and **This PC**. The field above the pieces finds one by its name, any program of the Start menu too. The button at the upper right turns the drawn tablet, so that you see your screen in both positions.

The pieces always fill the screen. One takes all of it, two share it, and the first ones are the larger ones. A page with many pieces scrolls on the tablet.

| With the keyboard | What it does |
| --- | --- |
| Enter in the list of pieces | Adds the piece. |
| Arrows on the tablet | Go to another piece. |
| Ctrl and an arrow | Moves the piece. |
| F2 | Gives the piece a name of up to 24 characters. A right click does the same. |
| Delete | Removes the piece. |
| Ctrl+Z | Takes back the last change. |

## Permissions come with the pieces

Each piece says what it allows. An amber line is a risk, such as typing in any program.

- **Placing** a piece allows what it needs at once, and removing the last piece that needs a permission blocks it again.
- **Your first screen** blocks everything that none of its pieces needs, also what you allowed before.
- **A permission that you block yourself** under **Settings → Permissions** stays blocked. The piece shows a lock. Click the lock to allow it again.
- **A program** on your screen needs only `app.screen`, which opens the programs on the screen and no other one. The piece **All programs** needs `app.open`, which opens all of them.
- **A macro** also allows every action in its steps.

## Pieces

| Group | What it has |
| --- | --- |
| **Sound** | The volume of the PC, and the media keys. |
| **This PC** | Mouse and keyboard, lock, show desktop, task view, screenshot, sleep and shortcuts. |
| **Code** | Review code, agents, your project, VS Code, tests, builds, tasks, output, local servers, Docker and WSL. |
| **Live** | The clock, the connection, the uptime of the Host and the state of the PC. They only show something. |
| **Files, scripts and macros** | The [slots](pc-actions.md#files-and-folders) that you filled. |
| **Programs** | Every program of the Start menu. |

The volume and the live pieces work on the screen itself. The others press something on the PC or open a tool. **Back** returns to your screen.

## Pages

Make up to eight pages with up to 24 pieces each. Choose **+** above the drawn tablet for a new one. A right click on its name renames, moves or deletes it. With two pages or more, the tablet shows their names in a row at the top. With one page there is no row.

## Pages that follow a program

The tablet can change to a page when a program comes to the front on the PC. When Notepad is in front, for example, it shows your page **Writing**.

1. In the Windows program, make a page named **Writing**.
2. Type `host.window` in the [Host console](console.md) and switch to the program within five seconds. It prints the process name.
3. Add the rule to [profiles.json](configuration.md#profilesjson). **Settings → Macros and pages** opens the file. Save it and choose **Apply files**.

A page that you choose by hand stays until another rule matches. The PC sends only the name of the page. The program name and the window title stay on the PC.

## Let Claude do it

Claude Code can put your screen together when you ask for it, such as "show only VS Code and the code review".

1. In the Windows program, choose **Settings → Claude → Copy**.
2. Paste the command in PowerShell and run it once.
3. Ask Claude, while the Windows program is open.

Claude can place, move, name and remove pieces, and **a piece that Claude places also allows its permissions at once**. Windows shows a notification for each change. Click it to undo the change. Claude can't fill a slot, write a script or a macro, change the pairing or press a piece.

The command adds the toolkit for every folder. An agent that you start from the tablet can then use it too. If that is more than you want, remove the toolkit:

```powershell
claude mcp remove --scope user shieldbreaker
```

## On the tablet

The top line shows the connection and **Settings**, and **Connect** while the tablet is not connected. **Settings** pairs the tablet and holds the PC address, the theme, **Disconnect** and the checks of the cable and the touch screen. The icon at the upper right shows or hides the Android system bars.

A piece answers your finger at once: it lights up where you touch it. Then it waits for the PC and shows its answer. While the tablet is not connected, it shows your last screen, dimmed.

A lock means that the PC [blocks the action](pc-actions.md#allow-an-action). You can [ask for it](pc-actions.md#ask-from-the-tablet) there.

## Theme

Tap **Settings → Theme** on the tablet and choose **Original** or **High contrast**.

## Language

The app is in Portuguese on a tablet that is set to Portuguese, and in English otherwise. Change the language in the settings of Android. A name that you typed stays as it is. The Windows program is in English.

## Pages from an older version

Older versions made pages on the tablet. Those pages are no longer shown, and the layout file can't be imported any more. The app does not delete the saved pages.

[Documentation index](README.md)

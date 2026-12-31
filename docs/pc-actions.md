# PC actions

An action is one thing that the PC can do when you tap a button: send a shortcut or a media key, open a program or a file, run a script or a macro.

## Allow an action

Every action starts blocked. In the [Windows program](program.md), turn on its switch under **What the tablet may do**. It stays allowed until you turn the switch off.

In the Host console:

```text
action.list
```

```text
action.allow app.notepad
```

`action.list` shows each action and whether it is allowed. `action.revoke` with the ID blocks it again. `action.test` with the ID runs an allowed action from the console, so you can try it without the tablet. In the console, every permission ends when the Host exits. The tablet can't grant anything. It can only [ask you](#ask-from-the-tablet).

On the tablet, the place **Control** shows every action. You can also put the ones that you use most on [a page of yours](deck.md#buttons). The tablet sends only the name of the action.

## Ask from the tablet

A tap on something that is blocked says so. Tap **Ask the PC** next to that message, and the Windows program opens a small window near the clock with the permission and its risk. Choose **Allow** or **Don't allow** there.

- Only the person at the PC answers. While the question is open, the mouse and the keyboard of the tablet do nothing.
- One question is open at a time, for up to 60 seconds. **Cancel** on the tablet takes it back.
- After a no, the same permission can be asked for again after a minute. After three times no in a row, the tablet can't ask until the Host starts again.
- While the PC is locked, the tablet can't ask.
- The tablet doesn't repeat the tap that was blocked. Tap again after the PC allowed it.

The console Host opens no window. It prints the command that allows the permission.

## Choose an action

| In the app | ID | What happens on the PC |
| --- | --- | --- |
| **PC counter +1** | `counter.increment` | Adds one to a test counter. |
| **Reset PC counter** | `counter.reset` | Sets the counter to zero. |
| **Ctrl+A** | `keyboard.selectall` | Sends Ctrl+A to the window in front. |
| **Ctrl+F** | `keyboard.find` | Sends Ctrl+F to the window in front. |
| **Open Notepad** | `app.notepad` | Opens Notepad. |
| **Open Calculator** | `app.calculator` | Opens Calculator. |
| **PC play/pause** | `media.playpause` | Sends the play/pause key. |
| **PC next track** | `media.next` | Sends the next track key. |
| **PC previous track** | `media.previous` | Sends the previous track key. |
| **PC mute toggle** | `media.mute` | Mutes or unmutes. |
| **PC volume up** | `media.volumeup` | Turns the volume up one step. |
| **PC volume down** | `media.volumedown` | Turns the volume down one step. |
| **Lock** | `pc.lock` | Locks the PC. |
| **Screen off** | `pc.screenoff` | Turns the screen off. A key or the mouse turns it on. |
| **Desktop** | `pc.desktop` | Shows the desktop, or brings the windows back. |
| **Task view** | `pc.taskview` | Shows all windows. |
| **Screenshot** | `pc.screenshot` | Saves a picture of the screen in the **Screenshots** folder of Windows. |
| **Sleep** | `pc.sleep` | Puts the PC to sleep. |
| **Open PC target 1** to **4** | `open.slot1` to `open.slot4` | Opens your file or folder. |
| **Run PC script 1** to **4** | `script.slot1` to `script.slot4` | Runs your script. |
| **Run PC macro 1** to **4** | `macro.slot1` to `macro.slot4` | Runs your steps. |

A success message means that Windows accepted the request. Check the PC for the effect.

**Sleep** asks on the tablet first, because the connection ends and the PC must be woken at the PC. A [macro](#macros) with `pc.sleep` does not ask.

On a PC with Modern Standby, which most recent laptops have, Windows goes to sleep as soon as its screen is turned off. **Screen off** then does the same as **Sleep**, without asking first. To see whether your PC has it, run `powercfg /a` and look for **S0**.

The names of the numbered slots come from the PC: the file or folder, the script without its extension, or the `name` of the [macro](configuration.md#macrosjson). The tablet gets only the names of the slots that you allowed. **Control** and the catalogue leave out empty slots and say where to fill them.

## Programs

Tap **Programs** on **Home** or **Control**. The screen lists the programs of the Start menu, classic ones and those from the Store. It needs the permission `app.open`, which lets the tablet see and open **every** program of that list.

- Type a few letters to search. Accents and capital letters make no difference.
- Tap a program to open it on the PC.
- Hold a program to pin it at the top. Pinned programs stay on the tablet.

Web links, documents, help pages and uninstallers are not in the list. A new program can take up to five minutes to show. The tablet gets a name and a short ID for each program, never its path.

## Volume

The bar below the controller shows the volume of the PC. Slide it to change the level, and tap the icon next to it to mute. It needs the permission `media.level` and follows the output device that Windows uses. A change on the PC shows after about five seconds. The keys **Volume up**, **Volume down** and **Mute** have permissions of their own.

## State of the PC

The end of **Control** shows how busy the PC is: processor, memory, free space of the disk of Windows and the battery of a laptop, with the time since Windows started. It needs the permission `pc.status`. The widget **PC load** puts processor and memory on [a page](deck.md#widgets).

## Mouse and keyboard

Tap **Mouse and keyboard** on **Home** or **Control**. The person at the PC allows two permissions: `input.mouse` and `input.keyboard`. Whoever holds the tablet can then use the PC like the person in front of it, so allow them only while you want that.

| On the tablet | On the PC |
| --- | --- |
| Slide one finger on the surface | The pointer moves. |
| Tap | A click. |
| Tap with two fingers | A click with the right button. |
| Slide two fingers | The window under the pointer scrolls. |
| Hold **Left button** and slide another finger on the surface | It drags. |
| Write in the field and tap **Send** | The program in front gets the text, with accents and emoji. |
| **Enter**, **Erase**, the arrows, **Copy** and the other pieces | The key or the shortcut of that name. **Switch** is Alt+Tab and **Start** is the Windows key. |

Nothing leaves the tablet before you tap **Send**. The log on the PC shows how many characters were typed, not which. If the PC refuses a part of a long text, the field keeps the rest.

While the PC is locked, the tablet says so and nothing is sent. The tablet also can't use the window of ShieldBreaker. Only **Switch** and **Start** work there, to leave it. Out of reach are also the questions of User Account Control and a program that runs as administrator. For the last one Windows gives no error.

## Shortcuts and media keys

A shortcut goes to the window that is in front on the PC at that moment. The Host refuses it while Ctrl, Shift, Alt, the Windows key or that letter is held down. A program that runs as administrator may not receive it.

A media key goes where Windows sends it, usually to the program that plays. It is refused while that key is held down.

## Files and folders

In the [Windows program](program.md#settings), choose **Settings → Files and scripts**, select a slot and pick a file or folder. Choose **Save** and allow the slot, for example `open.slot1`. You can also write [launch-targets.json](configuration.md#launch-targetsjson) yourself.

Windows opens a file with its default app and a folder with File Explorer. Programs, scripts, shortcuts and files without an extension are refused. Use a script slot to run a script.

## Scripts

The Host pins each script by its SHA-256 hash.

1. In the Windows program, choose **Settings → Files and scripts**, select a slot and choose **Choose script**. The program computes the hash.
2. Choose **Save**.
3. Allow `script.slot1`.
4. On the tablet, tap **Control → Script 1**, or add it to a page.

You can also write [authorized-scripts.json](configuration.md#authorized-scriptsjson) yourself.

The script runs on the PC with your rights, without a window and without arguments, in its own folder. The console prints its exit code when it ends. Its output is not captured or sent to the tablet. A PowerShell script follows the execution policy of the window that started the Host. One slot runs once at a time.

If you edit the script, its hash changes and the Host refuses to run it. The settings then show **Changed since you added it**. Choose **Use changed script** and **Save**, then allow the slot again. The pin covers that one file, not other files that the script calls.

## Macros

A macro is a short list of actions, pauses and conditions. Put up to four in [macros.json](configuration.md#macrosjson). **Settings → Macros and pages** opens the file, and **Apply files** reads it again. Then allow the slot.

The macro needs its own permission **and** the permission of every action that it can reach, in both branches of a condition. If one is missing, nothing runs and the console prints the grants that the macro needs.

One macro runs at a time. The console prints each macro as it starts, stops or finishes.

## When a button does not work

See [Blocked on the PC](troubleshooting.md#blocked-on-the-pc) and [An action fails](troubleshooting.md#an-action-fails).

[Documentation index](README.md)

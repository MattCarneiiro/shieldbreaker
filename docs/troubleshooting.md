# Troubleshooting

Find the message that you see, then read its cause and what to do. App messages show on the tablet. Host messages show in the log of the [Windows program](program.md), in the Host console or in the PowerShell window that runs a script.

- [The build or the install fails](#the-build-or-the-install-fails)
- [Pairing is refused](#pairing-is-refused)
- [The Host or a start script stops](#the-host-or-a-start-script-stops)
- [The tablet does not stay connected](#the-tablet-does-not-stay-connected)
- [Wi-Fi does not connect](#wi-fi-does-not-connect)
- [Blocked on the PC](#blocked-on-the-pc)
- [An action fails](#an-action-fails)
- [A developer tool shows an error](#a-developer-tool-shows-an-error)
- [A configuration entry is ignored](#a-configuration-entry-is-ignored)
- [The agent sign-in has expired](#the-agent-sign-in-has-expired)
- [The tablet runs out of charge](#the-tablet-runs-out-of-charge)
- [Start the pairing again](#start-the-pairing-again)

## The build or the install fails

| What you see | Cause | What to do |
| --- | --- | --- |
| PowerShell says that running scripts is disabled | Your execution policy blocks local scripts. | Run `Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned` in that window. |
| Gradle can't find Java or the Android SDK | `JAVA_HOME` or `ANDROID_HOME` is not set in this window. | Set both as in [Get started](getting-started.md#tell-powershell-where-the-tools-are). |
| `adb` is not recognized | Platform-Tools is not on the path. | Add it to the path, or pass `-Adb` with the full path of `adb.exe` to the script. |
| `adb devices` shows `unauthorized` | The tablet has not accepted this PC. | Unlock the tablet and accept **Allow USB debugging**. |
| `adb devices` shows nothing | A charge-only cable, or USB debugging is off. | Use a data cable and check **Developer options**. |
| `adb devices` shows nothing after the tablet restarted | The running `adb` server missed its return. | Unplug the cable and plug it in again. If that does not help, close other programs that use `adb`, run `adb kill-server` and try again. |
| The install reports an incompatible update | The installed app was signed on another PC. | Uninstall the app. This deletes its pairing, so [pair again](#start-the-pairing-again). Your screen is on the PC and comes back. |

## Pairing is refused

These messages come from **Settings → Tablet** in the Windows program.

| What you see | Cause | What to do |
| --- | --- | --- |
| **The tablet is not ready.** | **Prepare** was not done, or the app is not installed. | Tap **Settings → Pair with the PC → Prepare**, wait for **Ready to pair** and choose **Pair** again. |
| **The tablet is already paired with a PC.** | The tablet still trusts another PC, or this PC removed its pairing. | On the tablet, confirm **Settings → Pair with the PC → Forget**, tap **Prepare** and choose **Pair** again. |
| **This PC is paired with another tablet or with an older key of this one.** | One Windows user trusts one tablet. | [Start the pairing again](#start-the-pairing-again). |
| **Another ShieldBreaker Host runs on this PC.** | A console Host uses the pairing. | Type `host.exit` there and try again. |

These messages come from `Pair-USB.ps1`.

| What you see | Cause | What to do |
| --- | --- | --- |
| **Connect one trusted tablet and select Pair USB > Prepare in the app.** | The script can't read the tablet: no tablet, more than one, not authorized, or **Prepare** not done. | Connect only the tablet, tap **Settings → Pair with the PC → Prepare**, wait for **Ready to pair** and run the script again. For **ShieldBreaker Dev**, add `-Dev`. |
| **Cannot inspect the saved Host pin.** | `adb` failed while it read the tablet. | Reconnect the same tablet and run the script again. |
| **The tablet already has a Host. Verify or forget the old pairing first.** | The tablet is paired with another PC, or this PC removed its pairing. | [Start the pairing again](#start-the-pairing-again). |
| **Enrollment refused. Close the active Host and check the existing pairing.** | A Host is running, or this PC trusts another tablet or an older key of this one. One Windows user trusts one tablet. | Exit every Host. If it still fails, [start the pairing again](#start-the-pairing-again). |
| **Host pin write failed. Reconnect the same tablet and retry.** | The tablet did not save the PC's identity. | Do what the message says. |
| **Host pin mismatch. Existing trust was not replaced.** | The tablet trusts a different PC identity. | [Start the pairing again](#start-the-pairing-again). |

## The Host or a start script stops

| What you see | Cause | What to do |
| --- | --- | --- |
| **Host build failed.** | The build stopped. The reason is above this line. | Check that .NET 10 is installed and that no Host is still running. |
| **I/O failed. Check the pairing record and console.** | This PC is not paired yet, or another paired Host is running. | Exit the other Host, or [pair](getting-started.md#pair-the-tablet) first. |
| **Pairing unavailable. Check the local keys and pairing record.** | The PC can't use its pairing record or key. | [Start the pairing again](#start-the-pairing-again). |
| **Connection test unavailable:** followed by a code | The Host can't listen. `AddressAlreadyInUse` means that the port is taken. | Exit the other Host or program that uses TCP 38471 (USB) or 38472 (Wi-Fi). |
| **Device port 38471 is already mapped.** | An earlier USB run left its mapping. | Run `adb -d reverse --list`. If the line is from ShieldBreaker, run `adb -d reverse --remove tcp:38471`. |
| **Connect one authorized USB device.** | `adb` finds no usable tablet, or finds more than one USB device. | Check `adb devices` and keep only the tablet connected. |
| **Could not create the USB mapping.** | `adb` refused the mapping. | Reconnect the tablet and run the script again. |
| **The USB host stopped with an error.** | The Host ended with an error. The reason is above this line. | Look up that line on this page. |
| **Check adb -d reverse --list before starting another test.** | The script could not remove its USB mapping. | Run that command and remove the ShieldBreaker line. |

## The Windows program does not start or connect

The first lines of its window say what is missing.

| What you see | Cause | What to do |
| --- | --- | --- |
| **adb.exe was not found.** | The program can't find Platform-Tools. | Choose **Choose adb.exe...** and select it. |
| **No tablet on the cable.** while the cable is connected | USB debugging is off, the tablet asks for permission, or `adb` lost the tablet. | Wait half a minute. When Windows sees the tablet and `adb` lists no device, the program restarts `adb` up to three times. If the message stays, look at the tablet and reconnect the cable. |
| It says that another Host runs | A console Host uses the pairing. | Type `host.exit` there. The program then starts by itself. |
| It says that there is no pairing | This PC is not paired yet. | [Pair the tablet](getting-started.md#pair-the-tablet) under **Settings**. |
| It says that the network is public | Windows marks this Wi-Fi or cable network as public. | If it is your own network, mark it as private in the Windows settings. |

## The tablet does not stay connected

The header of the app shows the state of the connection.

| What you see | Cause | What to do |
| --- | --- | --- |
| **Reconnecting…** | The Host is not running, the cable is out, or Wi-Fi can't reach the PC. | Open the [Windows program](program.md) and read its first lines. The app retries by itself and waits at most 30 seconds between tries. |
| **Check pairing** | The tablet has no pairing, or the two sides no longer match. Retries stop. | Exit the Host, [start the pairing again](#start-the-pairing-again) and tap **Connect**. |
| **Invalid reply** | The app and the Host do not understand each other. Retries stop. | Build both from the same revision of the code. |
| It connects and disconnects again and again after an update | The app is newer than the Host. | Exit the Windows program, open the one of the same version and tap **Connect**. |
| **Disconnected** when you open the app | You tapped **Disconnect** before, so the app does not connect by itself. | Tap **Connect**. |
| Grants are gone after a restart | In the console, every grant ends when the Host exits. | Allow them again, or use the [Windows program](program.md), which remembers them. |
| The selected project is gone | The project is no longer in `workspaces.json`, or its folder is gone. | Choose another with the piece **Project**. |
| **Disconnect before running a USB check or changing pairing.** | These checks need the connection to be free. | Tap **Disconnect** first. |

## Wi-Fi does not connect

Wi-Fi needs a pairing that you made over USB. Check **Settings → This PC → Wi-Fi** in the [Windows program](program.md#wi-fi), or start a console Host with `.\scripts\Start-WifiTest.ps1`.

| What you see | Cause | What to do |
| --- | --- | --- |
| **Choose one local IPv4 address with -Address. Available addresses:** | The PC has no private address, or more than one. | Run the script with `-Address` and one of the listed addresses. |
| **Use a private IPv4 address, such as 192.168.1.10.** | The app accepts only a private IPv4 address. | Type the address that the program or the script shows. |
| **Wi-Fi unavailable** | The tablet has no active Wi-Fi network without a VPN. | Connect to Wi-Fi and turn off the VPN. |
| **Wi-Fi not verified** or **Reconnecting…** | The tablet can't reach the PC. | Check the list below. |
| The tablet joins the network in the Android settings and leaves it again | The network uses WPA3. The tablet could not stay on a WPA3 network in our tests. | Put the tablet on a WPA2 network that reaches the PC. Many routers can offer one. |
| **Wi-Fi verification unavailable. Check the pairing and local address.** | The Host could not start on that address. | Check the address and the pairing. |

Check these:

1. The tablet and the PC are on networks that can reach each other. The PC may use a cable.
2. The address is the current one. A router can give the PC a new address.
3. The router does not isolate Wi-Fi clients. Guest networks often do.
4. Windows Firewall lets inbound TCP 38472 reach the Host.

ShieldBreaker creates and changes no firewall rule. Windows may ask you about the Host when it first listens. You decide what to allow. If you answer **Allow** there, Windows lets that program receive connections on every port and from every address. If you add a rule, limit it to that port and to private networks. USB needs no firewall change.

## Blocked on the PC

Everything that acts on the PC starts blocked. Tap **Ask the PC** on the tablet to [be asked at the PC](pc-actions.md#ask-from-the-tablet). The PC owner allows it in the [Windows program](program.md), where it stays allowed, or in the Host console, where it ends when the Host exits.

| What you see | Cause | What to do |
| --- | --- | --- |
| A tile or button shows **Blocked on the PC** or a lock | The action has no grant. | Tap it to see its ID. Turn on the switch of that ID in the program, or type `action.allow` with it in the console. |
| **Blocked ·** with an action name | The same, seen after a tap. | Allow the ID that the message shows. For a slot, also check its [configuration](configuration.md). |
| **Blocked on the PC. Allow the permission of this tool in ShieldBreaker there.** | A developer tool has no grant. | Turn on its switch in the program. In the console, run `dev.list`, then `dev.allow` with the grant. |
| The log shows `Tablet` and `Needs dev.allow` | The tablet asked for something without its grant. | Allow it only if you want the tablet to do that. |
| A permission that you allowed is blocked again | Its file, script or macro changed, another tablet was paired, or `grants.json` was damaged. | Read the log, check the slot and allow it again. |
| **Can't ask the PC now** | The PC is locked, or it said no three times in a row. | Unlock the PC. Or turn the switch on in the program, or start the Host again. |
| **The PC didn't allow it** | Someone chose **Don't allow**, or nobody answered for a minute. | Ask again after a minute. |
| An agent's request is declined at once | `agent.approve` is not granted. | See [Approvals](agents.md#approvals). |

All IDs are in [Console commands and permissions](console.md#action-grants).

## An action fails

| What you see | Cause | What to do |
| --- | --- | --- |
| **Shortcut failed ·** | Ctrl, Shift, Alt, the Windows key or that letter is held on the PC, or the front window runs as administrator. | Release the keys or choose another window. |
| **The PC did not take the mouse** or **the keys** | The PC is locked, or someone holds Ctrl, Shift, Alt or the Windows key there. | Unlock the PC and let go of the keys. |
| **ShieldBreaker is in the way** | The pointer or the keyboard is on the window of ShieldBreaker, which the tablet can't use. | Tap **Switch**, point at another window, or close that one on the PC. |
| The mouse and the keyboard do nothing, without a message | The program in front runs as administrator. | Use it at the PC. |
| **Nothing on the PC for** a slot | The slot has no file, script or macro. | Fill it in [Settings](program.md#settings). |
| **The PC could not open** a program | Windows refused the start, or the program is gone. | Look at the PC. Tap the program again to read the new list. |
| **The PC did not do it ·** a key of **This PC** | The PC is locked, a key is held there, or the PC waits for your answer to a question of the tablet. | Unlock the PC, let go of its keys and answer the question. |
| **No sound output on the PC** | Windows has no output device. | Connect or enable one. |
| **Media key failed ·** | That media key is held down, or Windows refused it. | Release it and tap again. |
| **Could not open ·** | Windows refused the start, or the target changed or is gone. | Read the log on the PC and check the slot. |
| **Could not run ·** for a script | The script is still running, or the file changed since you pinned it. | Wait, or [pin the new hash](pc-actions.md#scripts) and restart the Host. |
| **Could not run ·** for a macro | A step has no grant, or another macro is running. | The log names the grants that are missing. |
| **Result unknown ·** or **Duplicate ·** | The tablet can't tell whether the PC did it. | **Check the PC before trying again.** |

## A developer tool shows an error

| What you see | What to do |
| --- | --- |
| **Select an available project first.** or **Choose a project under Projects first.** | Choose one with the piece **Project**. |
| **The selected folder is not a Git working tree root.** | Register the folder that holds `.git`. |
| **Could not read the changes on the Windows Host.** | Git needs an answer within two seconds. Try again. A repository with a clean or process filter in its settings can't be read. |
| **Git is unavailable on the Windows Host.** | Install Git, put it on the `PATH` and restart the Host. |
| **VS Code was not found on the PC.** | Install Visual Studio Code in its default folder. |
| **Docker is not running on the Windows Host.** | Start Docker Desktop. |
| **WSL is unavailable on the Windows Host.** | Check that `wsl --list` works on the PC. |
| **Another run is in progress on the PC. Only one runs at a time.** | Wait, or type `task.stop` in the console. Exiting the Host also ends it. |
| **The PC could not start it. Check the log there.** | Check the program and arguments of the task. |
| **The Host can't start this agent. Check its settings and the log on the PC.** | Check the program path in [agents.json](configuration.md#agentsjson). |

## A configuration entry is ignored

In the Windows program, **Settings** shows the error next to the list. The Host reads its files only when it starts. If an entry is wrong, the Host prints a line that starts with `Skipped` or says that a file was `ignored`, and it starts without that entry. Fix the file, then choose **Settings → Macros and pages → Apply files**, or restart the Host. [Configuration files](configuration.md) lists every field and limit.

A change that you expected but don't see usually means that the Host did not read the file again.

## The agent sign-in has expired

A session fails, for example with **Claude Code could not open the conversation.** or **The latest turn failed.**, and its **Error:** line talks about signing in.

The agents use their own sign-in on the PC. ShieldBreaker does not read or store it. On the PC, open a terminal, start `claude` and run `/login`, or run `codex login`. Then start a new session from the tablet.

## The tablet runs out of charge

A USB port of a PC may not give enough power while the screen is on. The level can fall even with the cable in.

- Charge the tablet with a wall charger that fits it. Over Wi-Fi you don't need the cable to the PC.
- When the tablet starts again, open **ShieldBreaker** and tap **Connect**. The pairing and your pages are still there.
- Check the tablet before long use. Stop using it if the battery looks swollen or the tablet gets unusually hot.

Leaving the tablet on a charger for a long time without watching it has not been verified.

## Start the pairing again

This removes the old pairing on both sides.

1. On the PC, choose **Settings → Tablet → Forget** in the Windows program. Without the program, exit every Host and run the command for your copy.

From the folder of the release:

```powershell
.\host\ShieldBreaker.Host.exe --forget
```

From source:

```powershell
dotnet run --project host/ShieldBreaker.Host -- --forget
```

2. On the tablet, tap **Settings → Pair with the PC → Forget** and confirm.
3. [Pair the tablet](getting-started.md#pair-the-tablet) again.

If you lose the tablet, step 1 is enough to lock it out.

[Documentation index](README.md)

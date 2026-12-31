# Arrange your deck

The app has four places in its bar, and a button to add things. The bar is below the content, or at the left when the tablet lies on its side.

| Place | What it holds |
| --- | --- |
| **Home** | The page that you chose, or the fixed page with the media controls, the volume, your project and your agents. |
| **Control** | Everything that the tablet can ask the PC to do, in groups. You don't have to add anything first. |
| **Add** (the button with **+**) | The catalogue of buttons and widgets for your pages. |
| **Projects** | Your [projects](projects.md) and the developer tools. |
| **Agents** | Your [agents](agents.md) and their sessions. |

The top line shows the connection, **Connect** and **Settings**. **Settings** pairs the tablet, holds the PC address, the theme, your pages as a file and the checks of the cable and the touch screen.

A piece answers your finger at once: it lights up where you touch it. Then it waits for the PC and shows its answer. Pieces that need the PC stay dark until the tablet is connected. A lock means that the PC [blocks the action](pc-actions.md#allow-an-action).

The icon at the upper right shows or hides the Android system bars.

## Language

The app is in Portuguese on a tablet that is set to Portuguese, and in English otherwise. Change the language in the settings of Android. The name of the page **Home** changes with it. Buttons that you already added keep their names. The Windows program is in English.

## Pages

Make your own pages for different activities.

- Tap **Pages** to switch pages.
- **New page** creates an empty page. Its name is unique and has at most 64 characters.
- While a page of yours is shown, **Pages** also offers **Rename** and **Delete**. Deleting a page removes its buttons and widgets and returns to **Home**.

The app saves every change on the tablet at once. Nothing is stored on the PC.

## Buttons

1. Tap **+** in the bar. The top of the catalogue names the page that gets the buttons. Tap it to choose another page. Without a page of yours, the app makes one.
2. Tap a piece. It is on the page at once, with its own name.
3. Tap a piece that is on the page to change its name or action, or to **Remove** it.
4. Tap **Done**.

The app suggests the name that the PC gives a [slot](pc-actions.md#choose-an-action). A name that you typed stays.

A name has at most 24 characters and is unique on its page. You can also hold a button on the page to change it.

A button only asks the PC to do an action. The PC must [allow that action](pc-actions.md#allow-an-action) first. A button that is not allowed shows a lock. The app checks the permissions again about every five seconds.

## Widgets

The group **Live** of the catalogue holds the widgets. They put information on a page. A page can hold each widget once. Tap it in the catalogue again to remove it.

| Widget | What it shows |
| --- | --- |
| **Clock** | The time on the tablet. |
| **Connection** | The state of the connection. |
| **PC load** | The processor and the memory of the PC. It needs the permission [`pc.status`](pc-actions.md#state-of-the-pc). |
| **Host uptime** | How long the Host has been running, or **Not connected**. |

Widgets only show information. They never ask the PC to do anything.

## Theme

Tap **Settings → Theme** and choose **Original** or **High contrast**.

## Export and import the layout

Keep a copy of your pages, or move them to another installation.

- Tap **Settings → Export or import pages → Export to a file** and choose where to save `shieldbreaker-layout.json`.
- Tap **Settings → Export or import pages → Import from a file** and choose a file. Read the summary, then tap **Replace**. It replaces all your pages, buttons, widgets and the theme.

The file holds names, action IDs, widgets and the theme. It holds no pairing, address or PC path. A file can be at most 256 KB, with 64 pages and 64 buttons on a page. A file that is not valid changes nothing.

Opening the file picker leaves the app, so it ends the connection. The app connects again when you return.

## Contextual pages

The deck can follow the program that you use on the PC. When Notepad is in front, for example, the tablet shows your page **Writing**.

1. On the tablet, create a page named **Writing**.
2. On the PC, type `host.window` in the [Host console](console.md) and switch to the program within five seconds. It prints the process name.
3. Add the rule to [profiles.json](configuration.md#profilesjson). **Settings → Macros and pages** in the [Windows program](program.md#settings) opens the file. Save it and choose **Apply files**.
4. Connect, tap **Pages** and turn on **Follow PC context**.

The profile name and the page name match without regard to case. When no rule matches, or the connection drops, the deck returns to the last page that you chose. Choosing a page by hand turns the option off. It is also off when you open the app again.

While the deck shows a page that it chose by itself, **Edit** and **Add button** are hidden. Choose the page by hand to edit it.

The PC sends only the profile name. The program name and the window title stay on the PC. A profile grants no permission.

[Documentation index](README.md)

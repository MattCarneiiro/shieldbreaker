using System.ComponentModel;
using System.Diagnostics;
using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>
/// Pairs the tablet, shows the permissions and the log, and edits the configuration files. Changes of the files wait in
/// memory until Save, and everything else acts at once.
/// </summary>
internal sealed class SettingsWindow : ShellForm
{
    private const string Programs = "Programs (*.exe;*.cmd;*.bat)|*.exe;*.cmd;*.bat";
    private static readonly string[] Kinds = ["Task", "Test", "Build"];
    private static readonly string[] AgentKinds = ["Codex", "Claude Code"];
    private static readonly string[] Accesses =
        ["Read: asks before a change", "Write: may change project files without asking"];

    /// <summary>One of the four slots, also while it is empty.</summary>
    private sealed record Slot<T>(int Number, T? Entry) where T : class;

    internal const string TabletPageName = "Tablet";
    private const string NeverPaired = "Permissions";

    private readonly DesktopHost host;
    private readonly StartupSwitch startup;
    private readonly LogBuffer log;
    private readonly PermissionList permissions;
    private readonly Button block;
    private readonly ShardSwitch wifi = new("Let the tablet connect over Wi-Fi", "", "");
    private readonly ShardSwitch atStartup = new("Start ShieldBreaker when you sign in", "", "");
    private readonly TextBox recent = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, MaxLength = 0,
        AccessibleName = "Recent log"
    };
    // Permissions and the log change on their own while the window is open.
    private readonly System.Windows.Forms.Timer live = new() { Interval = 700 };
    private long shownLog = -1;
    private bool updating;
    private readonly SettingsSession session;
    private HostSettings settings;
    private readonly List<Action> lists = [];
    private readonly Label pairState = Ui.Wrapping();
    private readonly Label pairResult = Ui.Wrapping();
    private readonly Button pair;
    private readonly Button forget;
    private readonly Button save;
    private readonly List<ShardTab> tabs = [];
    private bool busy;
    private bool saved;

    internal SettingsWindow(DesktopHost host, StartupSwitch startup, LogBuffer log, string? page = null)
    {
        this.host = host;
        this.startup = startup;
        this.log = log;
        permissions = new PermissionList((id, on) => host.Grants?.SetAllowed(id, on));
        block = new ShardButton("&Block all", "Block every permission", "lock", Tone.Danger);
        block.Click += (_, _) =>
        {
            host.Grants?.BlockAll();
            Live();
        };
        session = new SettingsSession(host.Folder);
        settings = session.Saved;
        Text = "ShieldBreaker settings";
        AccessibleName = Text;
        ClientSize = new Size(940, 600);
        MinimumSize = new Size(760, 480);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        pair = Ui.Command("&Pair", "Pair the tablet on the cable", Pair);
        forget = Ui.Command("&Forget", "Remove the pairing from this PC", Forget);
        save = Ui.Command("&Save", "Save the settings and apply them", Save);
        var cancel = Ui.Command("Cancel", "Close without saving", Close);
        var pages = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new(0) };
        var rail = new Panel
        {
            Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new(0, 4, 10, 0),
            AccessibleRole = AccessibleRole.PageTabList, AccessibleName = "Settings"
        };
        AddPage(TabletPageName, "tablet", TabletPage());
        AddPage("This PC", "pc", PcPage());
        AddPage(NeverPaired, "lock", PermissionsPage());
        AddPage("Projects", "project", ProjectsPage());
        AddPage("Tasks", "run", TasksPage());
        AddPage("Files and scripts", "script", Ui.Column((TargetsPage(), true), (ScriptsPage(), true)));
        AddPage("Servers and agents", "agent", Ui.Column((ServersPage(), true), (AgentsPage(), true)));
        AddPage("Macros and pages", "macro", FilesPage());
        AddPage("Claude", "agent", new ClaudeSettings());
        // The last docked control is the first from the top.
        rail.Controls.AddRange([.. Enumerable.Reverse(tabs)]);
        (tabs.FirstOrDefault(tab => tab.Text == page) ??
            tabs.First(tab => tab.Text == (host.IsPaired ? NeverPaired : TabletPageName))).Checked = true;
        var buttons = Ui.Row(cancel, save);
        buttons.FlowDirection = FlowDirection.RightToLeft;
        (save.TabIndex, cancel.TabIndex) = (0, 1);
        var window = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new(14, 10, 14, 10), BackColor = Color.Transparent
        };
        window.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 202));
        window.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        window.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        window.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        window.Controls.Add(rail, 0, 0);
        window.Controls.Add(pages, 1, 0);
        window.Controls.Add(buttons, 0, 1);
        window.SetColumnSpan(buttons, 2);
        Controls.Add(window);
        CancelButton = cancel;

        void AddPage(string title, string glyph, Control content)
        {
            content.Dock = DockStyle.Fill;
            content.Visible = false;
            content.AccessibleName ??= title;
            pages.Controls.Add(content);
            var tab = new ShardTab(title, glyph) { TabIndex = tabs.Count, Height = 40 };
            tab.CheckedChanged += (_, _) => content.Visible = tab.Checked;
            tabs.Add(tab);
        }
        live.Tick += (_, _) => Live();
        live.Start();
        Disposed += (_, _) => live.Dispose();
        ResumeLayout(performLayout: true);
        Render();
        Live();
    }

    /// <summary>True while closing would lose something that the owner changed.</summary>
    internal bool HasChanges => !saved && session.Changed(settings);

    // Like the tabs of Windows, Ctrl+Tab goes to the next page from anywhere in the window.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & ~Keys.Shift) != (Keys.Control | Keys.Tab)) return base.ProcessCmdKey(ref msg, keyData);
        int step = (keyData & Keys.Shift) != 0 ? tabs.Count - 1 : 1;
        var next = tabs[(tabs.FindIndex(tab => tab.Checked) + step) % tabs.Count];
        next.Checked = true;
        next.Focus();
        return true;
    }

    private void Render()
    {
        foreach (var render in lists) render();
        bool paired = host.IsPaired;
        pairState.Text = paired ? "This PC is paired with a tablet." : "No tablet is paired with this PC.";
        pair.Enabled = !busy;
        forget.Enabled = !busy && paired;
        save.Enabled = !busy && HasChanges;
    }

    private void Change(HostSettings changed)
    {
        settings = changed;
        Render();
    }

    private EntryList<T> List<T>(SettingsPart part, string caption, (string, int)[] columns,
        Func<IEnumerable<T>> entries, Func<T, string[]> cells) where T : class
    {
        var list = new EntryList<T>(caption, columns, entries, cells, session.Problems(part),
            () => OpenFile(session.FilePath(part)));
        lists.Add(list.Render);
        return list;
    }

    // ---- What changes by itself

    private void Live()
    {
        updating = true;
        try
        {
            var grants = host.Grants?.List() ?? [];
            block.Enabled = permissions.Enabled = grants.Count > 0;
            permissions.Render(grants);
            wifi.Checked = host.WifiEnabled;
            atStartup.Checked = StartsWithWindows();
            RenderLog();
        }
        finally
        {
            updating = false;
        }
    }

    private Control PermissionsPage()
    {
        var note = Ui.Wrapping("Putting a piece on the screen allows what it needs. Here you can block or allow by hand. " +
            "These switches act at once, without Save.");
        note.ForeColor = Palette.InkSoft;
        permissions.Dock = DockStyle.Fill;
        return Ui.Column((note, false), (permissions, true), (Ui.Row(block), false));
    }

    private Control PcPage()
    {
        wifi.CheckedChanged += (_, _) =>
        {
            if (!updating) host.SetWifi(wifi.Checked);
        };
        atStartup.CheckedChanged += (_, _) => ChangeStartup();
        foreach (var choice in new[] { wifi, atStartup })
        {
            choice.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            choice.Height = 44;
        }
        recent.Font = Typeface.Mono(9);
        recent.ForeColor = Palette.InkSoft;
        return Ui.Column((wifi, false), (atStartup, false), (Ui.Title("Recent log", 11), false),
            (new FieldFrame(recent, fills: true), true));
    }

    private void RenderLog()
    {
        long version = log.Version;
        // A selection stays while the owner copies from the log.
        if (version == shownLog || recent.SelectionLength > 0) return;
        shownLog = version;
        recent.Text = string.Join(Environment.NewLine, log.Lines());
        recent.SelectionStart = recent.TextLength;
        recent.ScrollToCaret();
    }

    private bool StartsWithWindows()
    {
        try
        {
            return startup.Enabled;
        }
        catch (Exception error) when (IsRegistryError(error))
        {
            return false;
        }
    }

    private void ChangeStartup()
    {
        if (updating) return;
        try
        {
            startup.Set(atStartup.Checked);
        }
        catch (Exception error) when (IsRegistryError(error))
        {
            Ui.Tell(this, "Windows did not allow the change.");
            Live();
        }
    }

    private static bool IsRegistryError(Exception error) =>
        error is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    // ---- Tablet

    private Control TabletPage()
    {
        var steps = Ui.Wrapping("1. Connect the tablet with the cable, with USB debugging on. Connect no other " +
            "Android device.\n\n2. On the tablet, open ShieldBreaker, then Settings, and tap Pair with the PC and " +
            "Prepare. Wait for Ready to pair.\n\n3. Choose Pair here.\n\n4. On the tablet, tap Connect.");
        var note = Ui.Wrapping("Forget removes the pairing and every permission from this PC. A lost tablet can't " +
            "connect any more. Both buttons act at once, without Save.");
        pairState.Font = Typeface.Facet(13);
        pairState.Margin = new(3, 6, 3, 10);
        pairResult.Font = Typeface.Facet(10.25f);
        steps.Font = Typeface.Body(10.25f);
        steps.Margin = new(3, 6, 3, 14);
        note.ForeColor = Palette.InkSoft;
        var adb = Ui.Command("Choose &adb.exe...", "Choose where adb.exe is",
            () => MainWindow.ChooseAdb(this, host));
        return Ui.Column((pairState, false), (steps, false), (Ui.Row(pair, forget, adb), false),
            (pairResult, false), (note, false), (new Panel(), true));
    }

    private void Pair() => Act("Pairing. This can take some seconds.", () => host.Pair(),
        "The tablet is paired. Tap Connect on it.");

    private void Forget()
    {
        string running = host.HasRunningWork ? "A task or an agent is running. Forget ends it.\n\n" : "";
        if (!Ui.Ask(this, running + "The tablet will not connect to this PC any more, and its permissions are " +
            "removed.\n\nDo you want to forget the tablet?", "Forget")) return;
        Act("Removing the pairing.", host.Forget, "The pairing is removed. On the tablet, also open Settings and " +
            "tap Pair with the PC and Forget.");
    }

    /// <summary>Runs away from the window's thread, because adb and the end of a session take seconds.</summary>
    private async void Act(string during, Func<Task<string>> action, string done)
    {
        if (busy) return;
        busy = true;
        pairResult.Text = during;
        Render();
        string result;
        try
        {
            result = await Task.Run(action);
        }
        catch (Exception error)
        {
            // The message could hold a path, so only the type shows.
            result = $"That failed: {error.GetType().Name}.";
        }
        if (IsDisposed) return;
        busy = false;
        Ui.Say(pairResult, result.Length == 0 ? done : result);
        Render();
    }

    // ---- Projects

    private EntryList<Workspace> ProjectsPage() => List<Workspace>(SettingsPart.Projects,
            "Folders that the tablet can choose", [("Name", 160), ("Folder", 400), ("State", 130)],
            () => settings.Projects, project => [project.Name, project.Path, SettingsCheck.State(project)])
        .With("&Add...", "Add a project", () => EditProject(null))
        .WithSelected("&Change...", "Change the project", EditProject)
        .WithSelected("&Remove", "Remove the project", project =>
        {
            int tasks = settings.Tasks.Count(task => task.Workspace == project.Name);
            if (tasks == 0 || Ui.Ask(this, $"This also removes the tasks of {project.Name}: {tasks}. The folder " +
                "stays.\n\nDo you want to remove the project?", "Remove")) Change(settings.WithoutProject(project));
        });

    private void EditProject(Workspace? old)
    {
        using var dialog = new EntryDialog(old is null ? "Add a project" : "Change the project");
        var name = dialog.AddText(SettingsCheck.Name, old?.Name ?? "");
        var folder = dialog.AddPath(SettingsCheck.Folder, old?.Path ?? "",
            (owner, current) => Ui.PickFolder(owner, "Choose the project folder", current));
        Workspace? project = null;
        var others = settings.Projects.Where(other => other != old).ToArray();
        if (!dialog.Run(this, () => SettingsCheck.CheckProject(name.Text, folder.Text, others, out project))) return;
        Change(old is null ? settings with { Projects = [.. settings.Projects, project!] }
            : settings.WithProject(old, project!));
    }

    // ---- Tasks

    private EntryList<WorkspaceTask> TasksPage() => List<WorkspaceTask>(SettingsPart.Tasks,
            "Commands that the tablet can run in a project",
            [("Project", 120), ("Name", 120), ("Kind", 60), ("Command", 270), ("State", 120)],
            () => settings.Tasks, task =>
            [
                task.Workspace, task.Name, Kinds[(int)task.Kind],
                string.Join(' ', task.Arguments.Prepend(Path.GetFileName(task.Program))), SettingsCheck.State(task)
            ])
        .With("&Add...", "Add a task", () => EditTask(null))
        .WithSelected("&Change...", "Change the task", EditTask)
        .WithSelected("&Remove", "Remove the task", task =>
            Change(settings with { Tasks = [.. settings.Tasks.Where(other => other != task)] }));

    private void EditTask(WorkspaceTask? old)
    {
        if (settings.Projects.Count == 0)
        {
            Ui.Tell(this, "Add a project first. A task runs in the folder of a project.");
            return;
        }
        using var dialog = new EntryDialog(old is null ? "Add a task" : "Change the task");
        string[] projects = [.. settings.Projects.Select(project => project.Name)];
        var project = dialog.AddChoice(SettingsCheck.Project, projects,
            old is null ? 0 : Array.IndexOf(projects, old.Workspace));
        var name = dialog.AddText(SettingsCheck.Name, old?.Name ?? "");
        var kind = dialog.AddChoice("Kind", Kinds, old is null ? 0 : (int)old.Kind);
        var program = dialog.AddPath(SettingsCheck.Program, old?.Program ?? "",
            (owner, current) => Ui.PickFile(owner, "Choose the program", Programs, current));
        string before = string.Join(Environment.NewLine, old?.Arguments ?? []);
        var arguments = dialog.AddLines(SettingsCheck.Arguments, before);
        dialog.AddNote("One argument in each line, without quotes. Empty lines don't count. The program runs with " +
            "your rights. If you already allowed tasks of this kind, the tablet can run it after Save.");
        WorkspaceTask? task = null;
        var others = settings.Tasks.Where(other => other != old).ToArray();
        if (!dialog.Run(this, () => SettingsCheck.CheckTask(project.Text, name.Text, (TaskKind)kind.SelectedIndex,
            program.Text,
            // A file made by hand can hold an empty argument, which these lines can't show.
            old is not null && arguments.Text == before ? old.Arguments
                : [.. arguments.Lines.Where(line => line.Length > 0)], others, out task))) return;
        Change(settings with
        {
            Tasks = old is null ? [.. settings.Tasks, task!]
                : [.. settings.Tasks.Select(other => other == old ? task! : other)]
        });
    }

    // ---- Files and scripts

    private EntryList<Slot<LaunchTarget>> TargetsPage() => List<Slot<LaunchTarget>>(SettingsPart.Targets,
            "Files and folders of the buttons Open PC target", [("Slot", 50), ("File or folder", 490), ("State", 130)],
            () => Slots(TargetLaunch.Slots, number => settings.Targets.FirstOrDefault(target => target.Slot == number)),
            slot => [$"{slot.Number}", slot.Entry?.Path ?? "", slot.Entry is null ? "Empty" : SettingsCheck.State(slot.Entry)])
        .WithSelected("Choose f&ile...", "Choose a file for the slot", slot =>
            SetTarget(slot.Number, Ui.PickFile(this, "Choose a file", "All files (*.*)|*.*", slot.Entry?.Path ?? "")))
        .WithSelected("Choose f&older...", "Choose a folder for the slot", slot =>
            SetTarget(slot.Number, Ui.PickFolder(this, "Choose a folder", slot.Entry?.Path ?? "")))
        .WithSelected("C&lear", "Clear the slot", slot => Change(settings with
        {
            Targets = [.. settings.Targets.Where(target => target.Slot != slot.Number)]
        }), slot => slot.Entry is not null);

    private void SetTarget(int slot, string? path)
    {
        if (path is null) return;
        if (SettingsCheck.CheckTarget(slot, path, out var target) is { } wrong)
        {
            Ui.Tell(this, wrong.Text);
            return;
        }
        Change(settings with { Targets = [.. settings.Targets.Where(other => other.Slot != slot), target!] });
    }

    private EntryList<Slot<AuthorizedScript>> ScriptsPage() => List<Slot<AuthorizedScript>>(SettingsPart.Scripts,
            "Scripts of the buttons Run PC script", [("Slot", 50), ("Script", 440), ("State", 180)],
            () => Slots(ScriptLaunch.Slots, number => settings.Scripts.FirstOrDefault(script => script.Slot == number)),
            slot => [$"{slot.Number}", slot.Entry?.Path ?? "", slot.Entry is null ? "Empty" : SettingsCheck.State(slot.Entry)])
        .WithSelected("C&hoose script...", "Choose a script for the slot", slot =>
            SetScript(slot.Number, Ui.PickFile(this, "Choose a script", "Scripts (*.ps1;*.bat;*.cmd)|*.ps1;*.bat;*.cmd",
                slot.Entry?.Path ?? "")))
        .WithSelected("&Use changed script", "Accept the script as it is now", slot =>
        {
            if (Ui.Ask(this, "Accept a change only if you made it. The slot needs your permission again after Save." +
                "\n\nDo you want to use the script as it is now?", "Use it")) SetScript(slot.Number, slot.Entry!.Path);
        }, slot => slot.Entry is { } script && File.Exists(script.Path) && SettingsCheck.State(script).Length > 0)
        .WithSelected("Clea&r", "Clear the slot", slot => Change(settings with
        {
            Scripts = [.. settings.Scripts.Where(script => script.Slot != slot.Number)]
        }), slot => slot.Entry is not null);

    private void SetScript(int slot, string? path)
    {
        if (path is null) return;
        if (SettingsCheck.CheckScript(slot, path, out var script) is { } wrong)
        {
            Ui.Tell(this, wrong.Text);
            return;
        }
        Change(settings with { Scripts = [.. settings.Scripts.Where(other => other.Slot != slot), script!] });
    }

    private static IEnumerable<Slot<T>> Slots<T>(int count, Func<int, T?> find) where T : class =>
        Enumerable.Range(1, count).Select(number => new Slot<T>(number, find(number)));

    // ---- Servers and agents

    private EntryList<LocalServer> ServersPage() => List<LocalServer>(SettingsPart.Servers,
            "Development servers of this PC to watch", [("Name", 200), ("Port", 80), ("Health path", 390)],
            () => settings.Servers, server => [server.Name, $"{server.Port}", server.Health ?? ""])
        .With("&Add...", "Add a server", () => EditServer(null))
        .WithSelected("&Change...", "Change the server", EditServer)
        .WithSelected("&Remove", "Remove the server", server =>
            Change(settings with { Servers = [.. settings.Servers.Where(other => other != server)] }));

    private void EditServer(LocalServer? old)
    {
        using var dialog = new EntryDialog(old is null ? "Add a server" : "Change the server");
        var name = dialog.AddText(SettingsCheck.Name, old?.Name ?? "");
        var port = dialog.AddText(SettingsCheck.Port, old is null ? "" : $"{old.Port}", "5173");
        var health = dialog.AddText(SettingsCheck.Health, old?.Health ?? "", "Optional, for example /health");
        LocalServer? server = null;
        var others = settings.Servers.Where(other => other != old).ToArray();
        if (!dialog.Run(this, () => SettingsCheck.CheckServer(name.Text, port.Text, health.Text, others, out server)))
            return;
        Change(settings with
        {
            Servers = old is null ? [.. settings.Servers, server!]
                : [.. settings.Servers.Select(other => other == old ? server! : other)]
        });
    }

    private EntryList<AgentDefinition> AgentsPage() => List<AgentDefinition>(SettingsPart.Agents, "Agents",
            [("Name", 130), ("Kind", 90), ("Program", 270), ("Access", 60), ("State", 120)],
            () => settings.Agents, agent =>
            [
                agent.Name, AgentKinds[(int)agent.Kind], agent.Program, agent.Access.ToString(), SettingsCheck.State(agent)
            ])
        .With("A&dd...", "Add an agent", () => EditAgent(null))
        .WithSelected("C&hange...", "Change the agent", EditAgent)
        .WithSelected("Re&move", "Remove the agent", agent =>
            Change(settings with { Agents = [.. settings.Agents.Where(other => other != agent)] }));

    private void EditAgent(AgentDefinition? old)
    {
        using var dialog = new EntryDialog(old is null ? "Add an agent" : "Change the agent");
        var name = dialog.AddText(SettingsCheck.Name, old?.Name ?? "");
        var kind = dialog.AddChoice("Kind", AgentKinds, old is null ? 0 : (int)old.Kind);
        var program = dialog.AddPath(SettingsCheck.Program, old?.Program ?? "",
            (owner, current) => Ui.PickFile(owner, "Choose the agent", "Programs (*.exe)|*.exe", current));
        var access = dialog.AddChoice("Access", Accesses, old is null ? 0 : (int)old.Access);
        dialog.AddNote("The settings of the agent itself can allow more.");
        AgentDefinition? agent = null;
        var others = settings.Agents.Where(other => other != old).ToArray();
        if (!dialog.Run(this, () => SettingsCheck.CheckAgent(name.Text, (AgentKind)kind.SelectedIndex, program.Text,
            (AgentAccess)access.SelectedIndex, others, out agent))) return;
        Change(settings with
        {
            Agents = old is null ? [.. settings.Agents, agent!]
                : [.. settings.Agents.Select(other => other == old ? agent! : other)]
        });
    }

    // ---- Macros and pages

    private Control FilesPage() => Ui.Column(
        (Ui.Title("Files without an editor"), false),
        (Ui.Wrapping("Macros and the pages by program have no editor yet. Open the file, change and save it, then " +
            "choose Apply files."), false),
        (Ui.Row(
            Ui.Command("Open &macros", "Open macros.json",
                () => OpenFile(Path.Combine(host.Folder, MacroLaunch.FileName), "macros")),
            Ui.Command("Open &pages by program", "Open profiles.json",
                () => OpenFile(Path.Combine(host.Folder, ContextualProfiles.FileName), "profiles")),
            Ui.Command("&Apply files", "Read the files again", ApplyFiles)), false),
        (Ui.Wrapping("The recent log of the main window says when an entry is skipped."), false),
        (new Panel(), true));

    /// <summary>Opens the file in Notepad. With a list name, a missing file is first made without entries.</summary>
    private void OpenFile(string path, string? list = null)
    {
        try
        {
            if (list is not null && !File.Exists(path))
            {
                Directory.CreateDirectory(host.Folder);
                File.WriteAllText(path, $"{{\r\n  \"version\": 1,\r\n  \"{list}\": []\r\n}}\r\n");
            }
            // Not the program that Windows has for .json, which could run the file.
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe"))
            {
                UseShellExecute = false
            };
            info.ArgumentList.Add(path);
            using var process = Process.Start(info);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Ui.Tell(this, "The file could not be opened.");
        }
    }

    private void ApplyFiles()
    {
        if (HasChanges)
        {
            Ui.Tell(this, "Save your other changes first. Save also reads these files again.");
            return;
        }
        if (MayInterrupt()) Reload();
    }

    // ---- Save

    private bool MayInterrupt() => !host.HasRunningWork ||
        Ui.Ask(this, "A task or an agent is running. New settings end it.\n\nDo you want to go on?", "Go on");

    private void Save()
    {
        if (busy || !MayInterrupt()) return;
        if (session.Save(settings) is { Length: > 0 } problem)
        {
            Ui.Tell(this, problem);
            return;
        }
        saved = true;
        Reload();
    }

    private async void Reload()
    {
        busy = true;
        Enabled = false;
        try
        {
            await Task.Run(host.Reload);
        }
        catch (Exception error)
        {
            if (!IsDisposed) Ui.Tell(this, $"The Host could not start again: {error.GetType().Name}.");
        }
        busy = false;
        saved = true;
        if (!IsDisposed) Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason is not (CloseReason.UserClosing or CloseReason.None)) return;
        if (busy) e.Cancel = true;
        else if (HasChanges && !Ui.Ask(this, "Your changes are not saved.\n\nDo you want to close without saving?", "Close"))
            e.Cancel = true;
    }
}

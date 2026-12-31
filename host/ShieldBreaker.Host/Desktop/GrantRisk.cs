namespace ShieldBreaker.Host.Desktop;

/// <summary>What the window says next to a grant that can do damage or show private text.</summary>
internal static class GrantRisk
{
    internal static string Warning(string id) => id switch
    {
        _ when ScriptLaunch.IsId(id) => "Risk: runs a script with your rights.",
        _ when MacroLaunch.IsId(id) => "Risk: runs several actions with one tap.",
        "task.run" or "test.run" or "build.run" => "Risk: runs code of the project with your rights.",
        "input.mouse" => "Risk: the tablet can click in any program of this PC.",
        "input.keyboard" => "Risk: the tablet can type in any program of this PC.",
        "app.screen" => "Risk: the tablet can start the programs that are on its screen.",
        "app.open" => "Risk: the tablet can start any program of the Start menu.",
        "pc.screenshot" => "Risk: saves what is on your screen, private things too.",
        "pc.sleep" => "Risk: stops the PC until someone wakes it there.",
        "git.diff" => "Risk: shows the content of your files on the tablet.",
        "log.read" => "Risk: shows the output of your tasks on the tablet.",
        "docker.read" => "Risk: shows your containers on the tablet.",
        "docker.control" => "Risk: starts and stops containers.",
        "agent.read" => "Risk: shows conversations and file content on the tablet.",
        "agent.prompt" => "Risk: an agent works in your projects.",
        "agent.approve" => "Risk: the tablet can allow what an agent asks to do.",
        "agent.cancel" => "Risk: stops the work of agents.",
        _ => ""
    };
}

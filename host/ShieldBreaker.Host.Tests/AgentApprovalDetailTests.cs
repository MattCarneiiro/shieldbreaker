using System.Text.Json;

namespace ShieldBreaker.Host.Tests;

/// <summary>What each adapter puts into a request, and how hidden characters are shown.</summary>
public sealed class AgentApprovalDetailTests
{
    private const string Folder = @"C:\Work\Shield";

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static (string Detail, string? Refusal) Command(string fields) =>
        CodexApproval.Command(Parse($"{{\"threadId\":\"T\",\"turnId\":\"U\",\"itemId\":\"i\",\"startedAtMs\":1{fields}}}"), Folder);

    private static string Lines(params string[] lines) => string.Join('\n', lines);

    [Theory]
    [InlineData("a b\tc\nd é 漢 😀 \\u202E", "a b\tc\nd é 漢 😀 \\u202E")]
    [InlineData("\u202Eabc\u2066\u200F\u061C", @"\u202Eabc\u2066\u200F\u061C")]
    [InlineData("a\u200Bb\u200D\uFEFF\u00AD\u2060", @"a\u200Bb\u200D\uFEFF\u00AD\u2060")]
    [InlineData("\u001b[2J\0\r\u007f\u0085", @"\u001B[2J\u0000\u000D\u007F\u0085")]
    [InlineData("a\u00A0b\u2003\u3000\u2028\u2029", @"a\u00A0b\u2003\u3000\u2028\u2029")]
    [InlineData("\u3164\u2800\u034F\uFE0F\uE000", @"\u3164\u2800\u034F\uFE0F\uE000")]
    [InlineData("x\U000E0041y", @"x\uDB40\uDC41y")]
    public void HiddenCharactersBecomeVisibleEscapes(string text, string shown)
    {
        Assert.Equal(shown, AgentApprovalText.Escape(text));
        Assert.Equal(shown, AgentApprovalText.Escape(shown));
    }

    [Fact]
    public void HalfASurrogatePairIsEscaped() =>
        Assert.Equal(@"a\uD800b\uDC00", AgentApprovalText.Escape("a\ud800b\udc00"));

    [Fact]
    public void ACommandShowsEverythingTheApprovalAllows()
    {
        var (detail, refusal) = Command("""
            ,"command":"git push\necho done","cwd":"D:\\Other","environmentId":"box",
            "reason":"Publish it","kind":"command","approvalId":null,
            "networkApprovalContext":{"host":"example.com","protocol":"https"},
            "additionalPermissions":{"network":{"enabled":true},"fileSystem":{"write":["D:\\Data"]}},
            "availableDecisions":["accept","decline"],"proposedExecpolicyAmendment":["git"],"later":null
            """);
        Assert.Null(refusal);
        Assert.Equal(Lines(
            "Command:",
            "    git push",
            "    echo done",
            "Folder:",
            @"    D:\Other",
            "Environment:",
            "    box",
            "Network access:",
            "    host example.com",
            "    protocol https",
            "Extra permissions:",
            "    {",
            "      \"network\": {",
            "        \"enabled\": true",
            "      },",
            "      \"fileSystem\": {",
            "        \"write\": [",
            "          \"D:\\\\Data\"",
            "        ]",
            "      }",
            "    }",
            "Agent's reason (text of the agent, not a part of the command):",
            "    Publish it"), detail);
    }

    [Theory]
    [InlineData(""","cwd":"C:\\Work\\Shield" """)]
    [InlineData(""","cwd":"c:/work/shield/" """)]
    [InlineData("")]
    public void TheProjectFolderIsNotRepeated(string cwd) =>
        Assert.Equal("Command:\n    ls", Command(""","command":"ls" """ + cwd).Detail);

    [Fact]
    public void ANetworkRequestNeedsNoCommand() => Assert.Equal(
        "Network access:\n    host a.test\n    protocol http",
        Command(""","networkApprovalContext":{"host":"a.test","protocol":"http"}""").Detail);

    [Theory]
    [InlineData(""","reason":"Trust me" """)]
    [InlineData(""","cwd":"D:\\Other" """)]
    [InlineData(""","additionalPermissions":{"network":{"enabled":true}}""")]
    public void WithoutACommandOrAHostThereIsNothingToApprove(string fields)
    {
        var (detail, refusal) = Command(fields);
        Assert.Equal(("", null), (detail, refusal));
    }

    [Theory]
    [InlineData(""","grantSession":true""")]
    [InlineData(""","skillMetadata":{"pathToSkillsMd":"x"}""")]
    [InlineData(""","kind":"writeStdin" """)]
    [InlineData(""","kind":"humanCommand" """)]
    [InlineData(""","kind":1""")]
    [InlineData(""","availableDecisions":["acceptForSession","decline"]""")]
    [InlineData(""","availableDecisions":"accept" """)]
    [InlineData(""","reason":{"text":"x"}""")]
    [InlineData(""","cwd":["D:\\"]""")]
    [InlineData(""","networkApprovalContext":{"host":"a.test"}""")]
    [InlineData(""","networkApprovalContext":{"host":"a.test","protocol":"http","ports":"all"}""")]
    [InlineData(""","additionalPermissions":"all" """)]
    public void ACommandWithAnythingUnknownIsRefused(string fields) => Assert.Equal(
        ("", "It asks for something that the Host can't show."), Command(""","command":"ls" """ + fields));

    private static string? Changes(string json) => CodexApproval.Changes(Parse(json), Folder);

    [Fact]
    public void AFileChangeShowsEveryPathAndDiff()
    {
        string? shown = Changes("""
            [{"path":"C:\\Work\\Shield\\new.txt","kind":{"type":"add"},"diff":"one\r\ntwo\r\n"},
             {"path":"C:\\Other\\old.txt","kind":{"type":"delete"},"diff":""},
             {"path":"C:\\Work\\Shield\\a.cs","kind":{"type":"update","move_path":"C:\\Work\\Shield\\..\\b.cs"},
              "diff":"@@ -1 +1 @@\n-a\n+b"}]
            """);
        Assert.Equal(Lines(
            "Add file:",
            "    new.txt",
            "Diff (with CR LF line ends):",
            "    one",
            "    two",
            "    ",
            "Delete file:",
            @"    C:\Other\old.txt",
            "Diff: (empty)",
            "Change file:",
            "    a.cs",
            "Move it to:",
            @"    C:\Work\Shield\..\b.cs",
            "Diff:",
            "    @@ -1 +1 @@",
            "    -a",
            "    +b"), shown);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""[{"path":"a","kind":{"type":"rename"},"diff":""}]""")]
    [InlineData("""[{"path":"a","kind":{"type":"add","mode":"755"},"diff":""}]""")]
    [InlineData("""[{"path":"a","kind":{"type":"add"},"diff":"","mode":"755"}]""")]
    [InlineData("""[{"path":"a","kind":{"type":"add"}}]""")]
    [InlineData("""[{"kind":{"type":"add"},"diff":""}]""")]
    [InlineData("""[{"path":"a","kind":{"type":"add"},"diff":""},{"path":"b"}]""")]
    public void AChangeThatCannotBeShownWholeIsUnknown(string json) => Assert.Null(Changes(json));

    [Fact]
    public void AFileRequestNeedsItsChange()
    {
        Assert.Equal(("", "The Host doesn't know which files would change."),
            CodexApproval.Files(Parse("""{"itemId":"i"}"""), null));
        Assert.Equal("It asks for something that the Host can't show.",
            CodexApproval.Files(Parse("""{"itemId":"i","scope":"session"}"""), "Change").Refusal);
        Assert.Equal(("", "It also asks to write in a folder until the session ends."),
            CodexApproval.Files(Parse("""{"grantRoot":"D:\\Data"}"""), "Change"));
        Assert.Equal((Lines("Change",
            "Agent's reason (text of the agent, not a part of the change):",
            "    Fix"), null), CodexApproval.Files(Parse("""{"grantRoot":null,"reason":"Fix"}"""), "Change"));
    }

    private static string Claude(string tool, string input, string? target = null) =>
        ClaudeApproval.Detail(tool, Parse(input), target, Folder);

    [Fact]
    public void AnEditShowsTheOldAndTheNewText()
    {
        Assert.Equal(Lines(
            "Tool:", "    Edit",
            "File:", @"    src\a.cs",
            "Every occurrence is replaced.",
            "Old text:", "- if (a)", "- New text:",
            "New text:", "+ if (b)", "+ "),
            Claude("Edit", """{"file_path":"C:\\Work\\Shield\\src\\a.cs","old_string":"if (a)\nNew text:","new_string":"if (b)\n","replace_all":true}"""));
        Assert.Equal(Lines(
            "Tool:", "    MultiEdit",
            "File:", "    a.cs",
            "Change 1 of 2:", "Old text:", "- a", "New text:", "+ b",
            "Change 2 of 2:", "Old text (with CR LF line ends):", "- c", "- d", "New text: (empty)"),
            Claude("MultiEdit", """{"file_path":"C:\\Work\\Shield\\a.cs","edits":[{"old_string":"a","new_string":"b"},{"old_string":"c\r\nd","new_string":""}]}"""));
        Assert.Equal(Lines(
            "Tool:", "    Write",
            "File:", @"    C:\Elsewhere\n.txt",
            "New content of the whole file:", "+ first", "+ last"),
            Claude("Write", """{"file_path":"C:\\Elsewhere\\n.txt","content":"first\nlast"}"""));
    }

    [Theory]
    [InlineData("Edit", """{"file_path":"a","old_string":"a","new_string":"b","also":"rm"}""", "\"also\": \"rm\"")]
    [InlineData("Edit", """{"file_path":"a","old_string":"a","new_string":"b","replace_all":"yes"}""", "\"replace_all\": \"yes\"")]
    [InlineData("Edit", """{"file_path":"a","old_string":"a","new_string":"b","new_string":"c"}""", "\"new_string\": \"c\"")]
    [InlineData("MultiEdit", """{"file_path":"a","edits":[{"old_string":"a"}]}""", "\"old_string\": \"a\"")]
    [InlineData("MultiEdit", """{"file_path":"a","edits":[]}""", "\"edits\": []")]
    [InlineData("Write", """{"file_path":"a","content":["x"]}""", "\"x\"")]
    public void AnUnexpectedEditShowsItsWholeInput(string tool, string input, string part)
    {
        string detail = Claude(tool, input, "a");
        Assert.StartsWith($"Tool:\n    {tool}\nTarget:\n    a\nInput:\n    {{", detail);
        Assert.Contains(part, detail);
    }

    [Fact]
    public void OtherToolsShowTheTargetAndTheWholeInput()
    {
        Assert.Equal(Lines(
            "Tool:", "    Bash",
            "Target:", "    git push",
            "Input:",
            "    {",
            "      \"command\": \"git push\",",
            "      \"description\": \"Publish\",",
            "      \"dangerouslyDisableSandbox\": true",
            "    }",
            "Agent's reason (text of the agent, not a part of the command):",
            "    Publish"),
            Claude("Bash", """{"command":"git push","description":"Publish","dangerouslyDisableSandbox":true}""",
                "git push"));
        Assert.Equal(Lines("Tool:", "    mcp__files__remove", "Input:", "    {", "      \"id\": 7", "    }"),
            Claude("mcp__files__remove", """{"id":7}"""));
    }

    [Fact]
    public void AnInputThatIsNotAnObjectLeavesNoDetail()
    {
        Assert.Equal("", Claude("Bash", "[]"));
        Assert.Equal("", ClaudeApproval.Detail("Bash", default, null, Folder));
    }
}

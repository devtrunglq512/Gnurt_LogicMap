using System.Linq;
using NUnit.Framework;

namespace Gnurt.LogicMap.Tests
{
    public class NameRulesTests
    {
        [Test]
        public void Words_SplitsCaseDigitsAndSeparators()
        {
            CollectionAssert.AreEqual(new[] { "waiting", "room" }, NameRules.Words("0_WaitingRoom"));
            CollectionAssert.AreEqual(new[] { "ui", "manager" }, NameRules.Words("UIManager"));
            CollectionAssert.AreEqual(new[] { "map", "goc" }, NameRules.Words("Map 1_Goc"));
        }

        [TestCase("LoadingScene", true)]
        [TestCase("MainScene", true)]
        [TestCase("0_WaitingRoom", true)]
        [TestCase("Lobby", true)]
        [TestCase("Map 1", false)]
        [TestCase("7_LethalRebound", false)]
        [TestCase("GameScene", false)]
        public void GuessRole(string name, bool core) =>
            Assert.AreEqual(core ? SectionRole.Core : SectionRole.Gameplay, NameRules.GuessRole(name));

        [TestCase("Maps", true)]
        [TestCase("MiniGames", true)]
        [TestCase("Mini Games", true)]
        [TestCase("Levels", true)]
        [TestCase("UI", false)]
        [TestCase("Characters", false)]
        public void LooksLikeSectionFolder(string folder, bool expected) => Assert.AreEqual(expected, NameRules.LooksLikeSectionFolder(folder));

        [Test]
        public void NaturalSort_OrdersNumbersByValue()
        {
            var sorted = new[] { "Map 10", "Map 2", "map 1", "Map 1_v2", "Map 1" }.OrderBy(n => n, NameRules.Natural).ToArray();
            CollectionAssert.AreEqual(new[] { "map 1", "Map 1", "Map 1_v2", "Map 2", "Map 10" }, sorted);
        }
    }

    public class CliLocatorTests
    {
        static readonly string[] Claude = { "claude" };

        [Test]
        public void Windows_UsesToolFoldersThenPathThenKnownFolders()
        {
            var list = CliLocator.Candidates(Claude, @"C:\Tools;""C:\Quoted Dir"";", @"C:\Users\me", @"C:\Users\me\AppData\Roaming",
                @"C:\Users\me\AppData\Local", windows: true, extraDirs: new[] { "%LOCALAPPDATA%/agy/bin" });
            Assert.AreEqual(System.IO.Path.Combine(@"C:\Users\me\AppData\Local/agy/bin", "claude.exe"), list[0], "thư mục riêng của công cụ xem trước");
            CollectionAssert.Contains(list, @"C:\Tools\claude.exe");
            CollectionAssert.Contains(list, @"C:\Tools\claude.cmd");
            CollectionAssert.Contains(list, @"C:\Quoted Dir\claude.exe");
            CollectionAssert.Contains(list, System.IO.Path.Combine(@"C:\Users\me", ".local", "bin", "claude.exe"));
            CollectionAssert.Contains(list, System.IO.Path.Combine(@"C:\Users\me\AppData\Roaming", "npm", "claude.cmd"));
            Assert.AreEqual(list.Count, list.Distinct().Count(), "không lặp");
        }

        [Test]
        public void Unix_AddsHomebrewAndLocalBinAndExpandsHome()
        {
            var list = CliLocator.Candidates(new[] { "cursor-agent", "agent" }, "/usr/bin:/usr/local/bin", "/Users/me", null, null,
                windows: false, extraDirs: new[] { "~/.local/bin" });
            var unix = list.Select(p => p.Replace(System.IO.Path.DirectorySeparatorChar, '/')).ToList();
            Assert.AreEqual("/Users/me/.local/bin/cursor-agent", unix[0]);
            Assert.AreEqual("/Users/me/.local/bin/agent", unix[1]);
            CollectionAssert.Contains(unix, "/opt/homebrew/bin/agent");
            Assert.AreEqual(1, unix.Count(p => p == "/usr/local/bin/cursor-agent"), "không lặp");
        }

        [TestCase("2.0.31 (Claude Code)\n", "2.0.31")]
        [TestCase("codex-cli 0.139.0", "0.139.0")]
        [TestCase("claude 1.2.3-beta.1", "1.2.3-beta.1")]
        [TestCase("command not found", null)]
        [TestCase(null, null)]
        public void ParseVersion(string output, string expected) => Assert.AreEqual(expected, CliLocator.ParseVersion(output));

        [TestCase("plain", "plain")]
        [TestCase("two words", "\"two words\"")]
        [TestCase("say \"hi\"", "\"say \\\"hi\\\"\"")]
        [TestCase(@"C:\a b\", @"""C:\a b\\""")]
        [TestCase("", "\"\"")]
        public void Quote_FollowsWindowsRules(string argument, string expected) => Assert.AreEqual(expected, CliLocator.Quote(argument));
    }
}

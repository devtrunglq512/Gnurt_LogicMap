using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Gnurt.LogicMap.Tests
{
    public class AiPromptTests
    {
        [Test]
        public void ReadFlow_HasRulesTaskSectionsAndContext()
        {
            string prompt = AiPrompt.ReadFlow("Project: Demo.", SectionKind.Scene, "Menu", "Assets/Scenes/Menu.unity", vietnamese: true);

            StringAssert.Contains("never create, edit or delete", prompt);
            StringAssert.Contains("whole flow of the scene \"Menu\" (Assets/Scenes/Menu.unity)", prompt);
            StringAssert.Contains("m_OnClick", prompt);
            StringAssert.Contains("Write in Vietnamese.", prompt);
            foreach (string heading in AiPrompt.Headings(true)) StringAssert.Contains("## " + heading, prompt);
            Assert.That(prompt.IndexOf("## Tóm tắt"), Is.LessThan(prompt.IndexOf("## Luồng chính")));
            Assert.That(prompt.IndexOf("## Luồng chính"), Is.LessThan(prompt.IndexOf("## Lưu ý")));
            StringAssert.Contains("## What LogicMap found\nProject: Demo.", prompt.Replace("\r", ""));
            Assert.IsTrue(prompt.EndsWith("Project: Demo."), "những gì LogicMap quét được nằm cuối");
        }

        [Test]
        public void ReadFlow_PrefabInEnglish_WithoutContext()
        {
            string prompt = AiPrompt.ReadFlow(null, SectionKind.Prefab, "Cut", "Assets/MiniGames/Cut.prefab", vietnamese: false);
            StringAssert.Contains("prefab (a map/minigame) \"Cut\"", prompt);
            StringAssert.Contains("prefab file (YAML)", prompt);
            StringAssert.Contains("## Main flow", prompt);
            StringAssert.Contains("Write in English.", prompt);
            StringAssert.DoesNotContain("## What LogicMap found", prompt);
        }
    }

    public class AiContextTests
    {
        [Test]
        public void ForSection_DescribesWhereItComesFromAndGoes()
        {
            var scan = Fake.SceneGame();
            scan.scripts.Single(s => s.name == "GameUI").loads.Add(Fake.Load("Loading", member: "OnHome", line: 9, condition: "lives == 0"));
            var analysis = new ProjectAnalysis(scan);
            var map2 = analysis.Find("Assets/Scenes/Map 2.unity");

            string context = AiContext.ForSection(analysis, map2);
            StringAssert.Contains("Target: scene \"Map 2\" (build index 3)", context);
            StringAssert.Contains("The game starts at scene \"Loading\"", context);
            StringAssert.Contains("Reached from:", context);
            StringAssert.Contains("-> Loading (when lives == 0)", context);
            StringAssert.Contains("Scripts used (", context);
        }
    }

    public class AiTextTests
    {
        [Test]
        public void Parse_ReadsHeadingsStepsBulletsCodeAndParagraphs()
        {
            const string markdown = "## Tóm tắt\nMàn chơi đầu tiên.\n\n**Luồng chính:**\n1. Start() nạp dữ liệu\n2) Bấm Play\n" +
                                    "- Thắng -> Map 2\n* Thua -> chơi lại\n---\n```\nvar a = 1;\nvar b = 2;\n```\n# Lưu ý #";
            var blocks = AiText.Parse(markdown);

            var expected = new[]
            {
                (AiBlockKind.Heading, "Tóm tắt", 0),
                (AiBlockKind.Paragraph, "Màn chơi đầu tiên.", 0),
                (AiBlockKind.Heading, "Luồng chính", 0),
                (AiBlockKind.Step, "Start() nạp dữ liệu", 1),
                (AiBlockKind.Step, "Bấm Play", 2),
                (AiBlockKind.Bullet, "Thắng -> Map 2", 0),
                (AiBlockKind.Bullet, "Thua -> chơi lại", 0),
                (AiBlockKind.Code, "var a = 1;\nvar b = 2;", 0),
                (AiBlockKind.Heading, "Lưu ý", 0),
            };
            CollectionAssert.AreEqual(expected, blocks.Select(b => (b.Kind, b.Text, b.Number)).ToList());
        }

        [Test]
        public void ToRichText_EscapesTagsAndFormatsBoldAndCode()
        {
            Assert.AreEqual("<b>Start()</b> gọi <color=#123456>Load‹int›()</color> khi a ≤ 3 → Map",
                AiText.ToRichText("**Start()** gọi `Load<int>()` khi a <= 3 -> Map", "#123456"));
            Assert.AreEqual("‹b›x‹/b›", AiText.ToRichText("<b>x</b>", "#123456"), "thẻ do AI viết không được thành định dạng");
            Assert.AreEqual("level > 3 và a < b", AiText.ToRichText("level > 3 và a < b", "#123456"), "so sánh thường giữ nguyên");
        }

        [Test]
        public void References_FindsFilesInOrderWithoutDuplicates()
        {
            const string text = "Xem `Assets/Scenes/Map 1.unity`, rồi Assets/Scripts/Menu.cs:42 và (Assets/Scripts/Menu.cs:42). " +
                                "Assets/Scripts/Menu.cs cũng có. Packages/com.x/Run.cs:7; Library/Foo.cs:1; MyAssets/Bar.cs:3; Assets/Prefabs/Coin.prefab.";
            var refs = AiText.References(text);

            CollectionAssert.AreEqual(new[]
            {
                ("Assets/Scenes/Map 1.unity", 0),
                ("Assets/Scripts/Menu.cs", 42),
                ("Packages/com.x/Run.cs", 7),
                ("Assets/Prefabs/Coin.prefab", 0),
            }, refs.Select(r => (r.Path, r.Line)).ToList());
            Assert.AreEqual("Map 1.unity", refs[0].Label);
            Assert.AreEqual("Menu.cs:42", refs[1].Label);
        }
    }

    public class AiSafetyTests
    {
        [Test]
        public void SanitizeForCmd_RemovesEveryCmdMetaCharacter()
        {
            string code = "SceneManager.LoadScene(\"Map \" + i); if (a && b || c > 1) x = y ^ 2 % 3; echo !PATH!\r\nnext line";
            string safe = CliLocator.SanitizeForCmd(code);
            foreach (char c in "\"&|<>^%!\r\n")
                Assert.IsFalse(safe.Contains(c), $"còn ký tự {c}");
            StringAssert.Contains("LoadScene('Map ' + i)", safe);
            StringAssert.Contains(" / next line", safe);
        }

        [Test]
        public void Ask_StopsTheChainWhenCancelled()
        {
            using (var cancel = new CancellationTokenSource())
            {
                var asked = new List<string>();
                var answer = AiRouter.AskAsync(new[] { "a", "b", "c" }, "hi", (id, prompt) =>
                {
                    asked.Add(id);
                    cancel.Cancel(); // người dùng bấm Dừng trong lúc công cụ đầu đang đọc
                    return Task.FromResult(new AiAttempt { Error = "cancelled" });
                }, cancel.Token).Result;

                Assert.IsTrue(answer.Cancelled);
                Assert.IsFalse(answer.Success);
                CollectionAssert.AreEqual(new[] { "a" }, asked, "không hỏi công cụ dự phòng sau khi đã dừng");
            }
        }

        [Test]
        public void Run_KillsTheProcessWhenCancelled()
        {
            bool windows = Path.DirectorySeparatorChar == '\\';
            using (var cancel = new CancellationTokenSource())
            {
                cancel.CancelAfter(800);
                var watch = Stopwatch.StartNew();
                var result = windows
                    ? ProcessRunner.RunAsync("powershell.exe", "-NoProfile -NonInteractive -Command \"Start-Sleep -Seconds 30\"", null, 60000, cancel: cancel.Token).Result
                    : ProcessRunner.RunAsync("/bin/sh", "-c \"sleep 30\"", null, 60000, cancel: cancel.Token).Result;
                Assert.IsTrue(result.Cancelled);
                Assert.IsFalse(result.TimedOut);
                Assert.Less(watch.Elapsed.TotalSeconds, 15, "tắt ngay khi bấm Dừng, không chờ hết 30 giây");
            }
        }

        [Test]
        public void Run_AlsoKillsChildProcessesWhenCancelled()
        {
            if (Path.DirectorySeparatorChar != '\\') Assert.Ignore("Chỉ Windows mới chạy công cụ AI qua cmd.exe.");
            // Giống bản npm: cmd.exe chạy một tiến trình con; con ghi file sau 4 giây nếu còn sống.
            string file = Path.Combine(Path.GetTempPath(), "gnurt_logicmap_kill_" + System.Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                using (var cancel = new CancellationTokenSource())
                {
                    cancel.CancelAfter(1500);
                    var result = ProcessRunner.RunAsync("cmd.exe",
                        $"/c powershell -NoProfile -NonInteractive -Command Start-Sleep -Seconds 4; Set-Content -LiteralPath '{file}' -Value x",
                        null, 60000, cancel: cancel.Token).Result;
                    Assert.IsTrue(result.Cancelled);
                }
                Thread.Sleep(5000);
                Assert.IsFalse(File.Exists(file), "tiến trình con cũng phải tắt theo");
            }
            finally
            {
                if (File.Exists(file)) File.Delete(file);
            }
        }
    }
}

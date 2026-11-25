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
        public void Build_HasRulesContextHistoryAndQuestionInOrder()
        {
            var history = new[] { new ChatTurn(true, "Map 1 là gì?"), new ChatTurn(false, "Là scene gameplay đầu tiên.") };
            string prompt = AiPrompt.Build("Page: scene \"Menu\"", history, "  Thắng thì đi đâu?  ", vietnamese: true);

            StringAssert.Contains("never create, edit or delete", prompt);
            StringAssert.Contains("Answer in Vietnamese.", prompt);
            int context = prompt.IndexOf("Page: scene \"Menu\"");
            int user = prompt.IndexOf("User: Map 1 là gì?");
            int assistant = prompt.IndexOf("Assistant: Là scene gameplay đầu tiên.");
            int question = prompt.IndexOf("## Question");
            Assert.That(context, Is.GreaterThan(0));
            Assert.That(user, Is.GreaterThan(context));
            Assert.That(assistant, Is.GreaterThan(user));
            Assert.That(question, Is.GreaterThan(assistant));
            Assert.IsTrue(prompt.EndsWith("Thắng thì đi đâu?"), "câu hỏi ở cuối, đã bỏ khoảng trắng");
        }

        [Test]
        public void Build_WithoutContextOrHistory_StaysShort()
        {
            string prompt = AiPrompt.Build(null, null, "Hi", vietnamese: false);
            StringAssert.Contains("Answer in English.", prompt);
            StringAssert.DoesNotContain("## What the user is looking at", prompt);
            StringAssert.DoesNotContain("## Conversation so far", prompt);
        }

        [Test]
        public void TrimHistory_KeepsRecentTurnsWithinBudget()
        {
            var many = Enumerable.Range(1, 10).Select(i => new ChatTurn(i % 2 == 1, "turn " + i)).ToList();
            var kept = AiPrompt.TrimHistory(many);
            Assert.AreEqual(AiPrompt.MaxHistoryTurns, kept.Count);
            Assert.AreEqual("turn 5", kept[0].Text);
            Assert.AreEqual("turn 10", kept[kept.Count - 1].Text);

            var longTurn = new ChatTurn(false, new string('x', AiPrompt.MaxTurnChars + 500));
            var trimmed = AiPrompt.TrimHistory(new[] { longTurn });
            Assert.LessOrEqual(trimmed[0].Text.Length, AiPrompt.MaxTurnChars + 2);

            var big = Enumerable.Range(0, 6).Select(_ => new ChatTurn(true, new string('y', 1400))).ToList();
            int total = AiPrompt.TrimHistory(big).Sum(t => t.Text.Length);
            Assert.LessOrEqual(total, AiPrompt.MaxHistoryChars, "không vượt tổng số ký tự");
        }
    }

    public class AiContextTests
    {
        [Test]
        public void ForSection_DescribesFlowAndSelectedBox()
        {
            var scan = Fake.SceneGame();
            scan.scripts.Single(s => s.name == "GameUI").loads.Add(Fake.Load("Loading", member: "OnHome", line: 9, condition: "lives == 0"));
            var analysis = new ProjectAnalysis(scan);
            var map2 = analysis.Find("Assets/Scenes/Map 2.unity");
            var selected = new LogicNode { Kind = NodeKind.Decision, Title = "OnHome()", Subtitle = "GameUI", AssetPath = "Assets/Scripts/GameUI.cs", Line = 9 };

            string context = AiContext.ForSection(analysis, map2, selected);
            StringAssert.Contains("Page: scene \"Map 2\" (build index 3)", context);
            StringAssert.Contains("The game starts at scene \"Loading\"", context);
            StringAssert.Contains("Reached from:", context);
            StringAssert.Contains("-> Loading (when lives == 0)", context);
            StringAssert.Contains("Selected box on the chart: Decision \"OnHome()\" (GameUI), file Assets/Scripts/GameUI.cs:9.", context);
        }

        [Test]
        public void ForOverview_ListsSectionsAndTargets()
        {
            var analysis = new ProjectAnalysis(Fake.SceneGame());
            string context = AiContext.ForOverview(analysis, null);
            StringAssert.Contains("Page: Game flow", context);
            StringAssert.Contains("- scene \"Loading\" (build index 0): Menu", context);
            StringAssert.Contains("- scene \"Menu\" (build index 1): Map 1, Map 2, Map 3", context);
            StringAssert.DoesNotContain("Map 4", context.Substring(context.IndexOf("Sections")), "scene ngoài build không nằm trong danh sách");
        }

        [Test]
        public void ForFolder_DescribesSelectedFileUsage()
        {
            var scan = Fake.SceneGame();
            const string coin = "Assets/Prefabs/Coin.prefab";
            scan.sections[2].uses.Add(coin);
            scan.prefabs.Add(new AssetInfo { path = coin, name = "Coin", scripts = { "Assets/Scripts/Coin.cs" } });
            var analysis = new ProjectAnalysis(scan);

            string context = AiContext.ForFolder(analysis, "Assets/Prefabs", 1, coin);
            StringAssert.Contains("Page: folder Assets/Prefabs (1 scenes/prefabs).", context);
            StringAssert.Contains("Selected file: " + coin, context);
            StringAssert.Contains("- Assets/Scripts/Coin.cs", context);
            StringAssert.Contains("Used in:\n- Assets/Scenes/Map 1.unity", context.Replace("\r", ""));

            StringAssert.DoesNotContain("Selected file", AiContext.ForFolder(analysis, "Assets/Prefabs", 1, null));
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
                    cancel.Cancel(); // người dùng bấm Dừng trong lúc công cụ đầu đang trả lời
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

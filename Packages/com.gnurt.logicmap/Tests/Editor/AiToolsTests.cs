using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Gnurt.LogicMap.Tests
{
    public class AiProvidersTests
    {
        [Test]
        public void Providers_AreWellFormed()
        {
            var ids = AiProviders.All.Select(p => p.Id).ToList();
            Assert.AreEqual(ids.Count, ids.Distinct().Count(), "id không trùng");
            CollectionAssert.DoesNotContain(ids, CustomAiProvider.Id);
            foreach (var provider in AiProviders.All)
            {
                Assert.IsNotEmpty(provider.Executables, provider.Id);
                Assert.IsTrue(provider.CanAsk, provider.Id);
                Assert.IsTrue(provider.PromptViaStdin || provider.AskArgs.Contains("{prompt}"), provider.Id + ": câu hỏi phải đi đâu đó");
                Assert.IsNotNull(provider.InstallWindows, provider.Id);
                Assert.IsNotNull(provider.InstallUnix, provider.Id);
                Assert.IsNotEmpty(provider.SignInVi, provider.Id);
            }
        }

        [Test]
        public void Providers_UseOfficialInstallers()
        {
            Assert.AreEqual("irm https://claude.ai/install.ps1 | iex", AiProviders.Find(AiProviders.Claude).InstallWindows);
            Assert.AreEqual("curl -fsSL https://claude.ai/install.sh | bash", AiProviders.Find(AiProviders.Claude).InstallUnix);
            Assert.AreEqual("irm https://chatgpt.com/codex/install.ps1 | iex", AiProviders.Find(AiProviders.Codex).InstallWindows);
            Assert.AreEqual("irm https://antigravity.google/cli/install.ps1 | iex", AiProviders.Find(AiProviders.Antigravity).InstallWindows);
            Assert.AreEqual("curl https://cursor.com/install -fsS | bash", AiProviders.Find(AiProviders.Cursor).InstallUnix);
        }

        [Test]
        public void Providers_NeverLetTheAiEditTheProject()
        {
            StringAssert.Contains("--sandbox read-only", AiProviders.Find(AiProviders.Codex).AskArgs);
            StringAssert.Contains("--mode ask", AiProviders.Find(AiProviders.Cursor).AskArgs);
            foreach (var provider in AiProviders.All)
            {
                StringAssert.DoesNotContain("dangerously", provider.AskArgs, provider.Id);
                StringAssert.DoesNotContain("--force", provider.AskArgs, provider.Id);
                StringAssert.DoesNotContain("--yolo", provider.AskArgs, provider.Id);
            }
        }

        [Test]
        public void Providers_OffByDefaultWhenTermsAdviseAgainst()
        {
            Assert.IsTrue(AiProviders.Find(AiProviders.Antigravity).OffByDefault);
            Assert.IsTrue(AiProviders.Find(AiProviders.Gemini).OffByDefault);
            Assert.IsFalse(AiProviders.Find(AiProviders.Claude).OffByDefault);
            Assert.IsFalse(AiProviders.Find(AiProviders.Codex).OffByDefault);
        }

        [Test]
        public void BuildAskArguments_QuotesPromptOrUsesStdin()
        {
            Assert.AreEqual("-p \"what is \\\"Map *\\\"?\"", AiProviders.Find(AiProviders.Claude).BuildAskArguments("what is \"Map *\"?"));
            Assert.AreEqual(AiProviders.Find(AiProviders.Codex).AskArgs, AiProviders.Find(AiProviders.Codex).BuildAskArguments("anything"));

            var custom = CustomAiProvider.Create("My AI", "my-ai", "run {prompt}", false);
            Assert.AreEqual("run \"hello world\"", custom.BuildAskArguments("hello world"));
            Assert.IsFalse(CustomAiProvider.Create("x", "x", "", false).CanAsk, "chưa khai tham số thì không hỏi được");
        }

        [Test]
        public void ShellCommand_RunsThroughPowerShellOrBash()
        {
            var windows = ShellCommand.For("irm https://claude.ai/install.ps1 | iex", windows: true);
            Assert.AreEqual("powershell.exe", windows.FileName);
            StringAssert.Contains("-ExecutionPolicy Bypass -Command \"irm https://claude.ai/install.ps1 | iex\"", windows.Arguments);

            var unix = ShellCommand.For("curl -fsSL https://claude.ai/install.sh | bash", windows: false);
            Assert.AreEqual("/bin/bash", unix.FileName);
            Assert.AreEqual("-lc \"curl -fsSL https://claude.ai/install.sh | bash\"", unix.Arguments);
        }
    }

    public class AiRouterTests
    {
        static readonly string[] Known = { "claude", "codex", "copilot", "custom" };

        [Test]
        public void NormalizeOrder_KeepsSavedDropsUnknownAppendsNew()
        {
            var order = AiRouter.NormalizeOrder(new[] { "codex", "old-tool", " claude ", "codex" }, Known);
            CollectionAssert.AreEqual(new[] { "codex", "claude", "copilot", "custom" }, order);
            CollectionAssert.AreEqual(Known, AiRouter.NormalizeOrder(null, Known));
        }

        [Test]
        public void Chain_SkipsDisabledAndMissingTools()
        {
            var ready = new HashSet<string> { "claude", "copilot", "custom" };
            var chain = AiRouter.Chain(Known, new[] { "custom" }, ready.Contains);
            CollectionAssert.AreEqual(new[] { "claude", "copilot" }, chain);
        }

        [Test]
        public void Ask_FallsBackUntilOneAnswers()
        {
            var asked = new List<string>();
            var answer = AiRouter.AskAsync(new[] { "claude", "codex", "copilot" }, "hi", (id, prompt) =>
            {
                asked.Add(id);
                switch (id)
                {
                    case "claude": return Task.FromResult(new AiAttempt { Error = "not signed in" });
                    case "codex": return Task.FromResult(new AiAttempt { Success = true, Output = "  " }); // trả lời rỗng cũng tính là hỏng
                    default: return Task.FromResult(new AiAttempt { Success = true, Output = "Hello" });
                }
            }).Result;

            Assert.IsTrue(answer.Success);
            Assert.AreEqual("copilot", answer.Answer.ProviderId);
            Assert.AreEqual("Hello", answer.Answer.Output);
            CollectionAssert.AreEqual(new[] { "claude", "codex", "copilot" }, asked);
            Assert.AreEqual("not signed in", answer.Attempts[0].Error);
            Assert.AreEqual("empty answer", answer.Attempts[1].Error);
        }

        [Test]
        public void Ask_StopsAtFirstAnswerAndSurvivesExceptions()
        {
            var asked = new List<string>();
            var answer = AiRouter.AskAsync(new[] { "a", "b", "c" }, "hi", (id, prompt) =>
            {
                asked.Add(id);
                if (id == "a") throw new IOException("crashed");
                return Task.FromResult(new AiAttempt { Success = true, Output = id });
            }).Result;
            Assert.AreEqual("b", answer.Answer.Output);
            CollectionAssert.AreEqual(new[] { "a", "b" }, asked, "có câu trả lời thì không hỏi tiếp");
            Assert.AreEqual("crashed", answer.Attempts[0].Error);
        }

        [Test]
        public void Ask_ReportsFailureWhenNothingWorks()
        {
            var answer = AiRouter.AskAsync(new string[0], "hi", (id, prompt) => Task.FromResult(new AiAttempt())).Result;
            Assert.IsFalse(answer.Success);
            Assert.IsEmpty(answer.Attempts);
        }
    }

    public class ProcessRunnerTests
    {
        static bool IsWindows => Path.DirectorySeparatorChar == '\\';

        [Test]
        public void Run_SendsStdinAndSeparatesErrors()
        {
            var output = new List<string>();
            var errors = new List<string>();
            var result = IsWindows
                ? ProcessRunner.RunAsync("cmd.exe", "/c more", Collect(output), 20000, Collect(errors), "xin chào\nline two").Result
                : ProcessRunner.RunAsync("/bin/cat", "", Collect(output), 20000, Collect(errors), "xin chào\nline two").Result;
            Assert.IsTrue(result.Succeeded, result.Error);
            CollectionAssert.Contains(output, "line two");
            Assert.IsEmpty(errors);
        }

        [Test]
        public void Wrap_RunsCmdFilesThroughCmdExe()
        {
            var wrapped = ProcessRunner.Wrap(@"C:\npm\claude.cmd", "--version");
            Assert.AreEqual("cmd.exe", wrapped.fileName);
            Assert.AreEqual("/c \"\"C:\\npm\\claude.cmd\" --version\"", wrapped.arguments);

            var direct = ProcessRunner.Wrap(@"C:\bin\claude.exe", "--version");
            Assert.AreEqual(@"C:\bin\claude.exe", direct.fileName);
            Assert.AreEqual("--version", direct.arguments);
        }

        [Test]
        public void StripAnsi_RemovesColorsAndCursorCodes()
        {
            // Dùng \u001B thay vì \x1B: \x trong C# ăn tiếp chữ số hex phía sau ("\x07D" là một ký tự).
            Assert.AreEqual("Installing Claude Code 2.1.0", ProcessRunner.StripAnsi("\u001B[?25l\u001B[32mInstalling\u001B[0m Claude Code 2.1.0\r"));
            Assert.AreEqual("Done ✔", ProcessRunner.StripAnsi("\u001B]0;title\u0007Done ✔"));
            Assert.AreEqual("plain", ProcessRunner.StripAnsi("plain"));
        }

        [Test]
        public void Run_CollectsOutputAndExitCode()
        {
            var lines = new List<string>();
            var result = IsWindows
                ? ProcessRunner.RunAsync("cmd.exe", "/c echo one& echo two 1>&2& exit /b 3", Collect(lines), 20000).Result
                : ProcessRunner.RunAsync("/bin/sh", "-c \"echo one; echo two 1>&2; exit 3\"", Collect(lines), 20000).Result;

            Assert.IsNull(result.Error);
            Assert.IsFalse(result.TimedOut);
            Assert.AreEqual(3, result.ExitCode);
            Assert.IsFalse(result.Succeeded);
            CollectionAssert.Contains(lines, "one");
            CollectionAssert.Contains(lines, "two");
        }

        [Test]
        public void Run_MissingProgramReportsError()
        {
            var result = ProcessRunner.RunAsync("gnurt-no-such-program-xyz", "", null, 5000).Result;
            Assert.IsNotNull(result.Error);
            Assert.IsFalse(result.Succeeded);
        }

        [Test]
        public void Run_StopsWhenTooSlow()
        {
            var result = IsWindows
                ? ProcessRunner.RunAsync("powershell.exe", "-NoProfile -NonInteractive -Command \"Start-Sleep -Seconds 20\"", null, 1500).Result
                : ProcessRunner.RunAsync("/bin/sh", "-c \"sleep 20\"", null, 1500).Result;
            Assert.IsTrue(result.TimedOut);
            Assert.IsFalse(result.Succeeded);
        }

        static System.Action<string> Collect(List<string> lines) => line =>
        {
            lock (lines) lines.Add(line.Trim());
        };
    }
}

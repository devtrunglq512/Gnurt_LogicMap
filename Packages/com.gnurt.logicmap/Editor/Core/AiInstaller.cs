using System;
using System.Collections.Generic;
using System.Linq;
using Gnurt.Editor;
using UnityEditor;
using UnityEngine;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Cài một công cụ AI bằng lệnh cài chính thức của nhà cung cấp, chạy ẩn ở nền và giữ lại output để hiện lên.
    /// Luôn hỏi người dùng trước khi chạy vì lệnh tải và chạy script từ Internet. Mỗi lúc chỉ cài một công cụ.
    /// </summary>
    internal static class AiInstaller
    {
        public enum Status
        {
            Idle,
            Running,
            Succeeded,
            Failed,
        }

        const int MaxLines = 200;
        const int TimeoutMs = 15 * 60 * 1000;
        static readonly GLogger Log = GLog.Tag("LogicMap");
        static readonly List<string> Lines = new List<string>();
        static readonly object Lock = new object();
        static bool _notifyQueued;

        public static Status State { get; private set; }
        public static string ProviderId { get; private set; } // công cụ đang (hoặc vừa) cài
        public static string Error { get; private set; }

        /// <summary>Bắn trên main thread khi trạng thái đổi hoặc có dòng output mới.</summary>
        public static event Action Changed;

        public static bool IsRunning => State == Status.Running;

        static bool Windows => Application.platform == RuntimePlatform.WindowsEditor;

        public static ShellCommand CommandFor(AiProvider provider)
        {
            string command = provider?.InstallCommand(Windows);
            return command == null ? null : ShellCommand.For(command, Windows);
        }

        /// <summary>Mấy dòng output cuối của trình cài.</summary>
        public static List<string> Tail(int count)
        {
            lock (Lock) return Lines.Skip(Math.Max(0, Lines.Count - count)).ToList();
        }

        public static void Install(string id)
        {
            if (IsRunning) return;
            var provider = AiTools.Provider(id);
            var command = CommandFor(provider);
            if (command == null) return;

            string signIn = Loc.T(provider.SignInEn, provider.SignInVi);
            bool confirmed = EditorUtility.DisplayDialog(
                Loc.T($"Install {provider.Name}", $"Cài {provider.Name}"),
                Loc.T($"LogicMap will run the official installer from {provider.Vendor}:\n\n{command.Display}\n\n{signIn}",
                    $"LogicMap sẽ chạy lệnh cài chính thức của {provider.Vendor}:\n\n{command.Display}\n\n{signIn}"),
                Loc.T("Install", "Cài"),
                Loc.T("Cancel", "Huỷ"));
            if (!confirmed) return;

            lock (Lock) Lines.Clear();
            State = Status.Running;
            ProviderId = id;
            Error = null;
            Changed?.Invoke();
            Log.Info($"Đang cài {provider.Name}: {command.Display}");

            ProcessRunner.RunAsync(command.FileName, command.Arguments, AddLine, TimeoutMs)
                .ContinueWith(task => MainThread.Run(() => Finish(provider, task.Result)));
        }

        // Chạy ở thread nền: chỉ ghi lại dòng, gom lại rồi báo giao diện ở main thread.
        static void AddLine(string line)
        {
            line = ProcessRunner.StripAnsi(line).Trim();
            if (line.Length == 0) return;
            lock (Lock)
            {
                Lines.Add(line);
                if (Lines.Count > MaxLines) Lines.RemoveAt(0);
                if (_notifyQueued) return;
                _notifyQueued = true;
            }
            MainThread.Run(() =>
            {
                lock (Lock) _notifyQueued = false;
                Changed?.Invoke();
            });
        }

        static void Finish(AiProvider provider, ProcessResult result)
        {
            if (result.Error != null)
                Error = Loc.T("Could not start the installer: ", "Không chạy được trình cài: ") + result.Error;
            else if (result.TimedOut)
                Error = Loc.T("The installer took too long and was stopped.", "Trình cài chạy quá lâu nên đã bị dừng.");
            else if (result.ExitCode != 0)
                Error = Loc.T($"The installer exited with code {result.ExitCode}.", $"Trình cài thoát với mã {result.ExitCode}.");
            else
                Error = null;

            State = Error == null ? Status.Succeeded : Status.Failed;
            if (Error == null) Log.Info($"Đã cài xong {provider.Name}");
            else Log.Warning($"{provider.Name}: {Error}");
            Changed?.Invoke();
            AiTools.Check(provider.Id); // tìm lại lệnh vừa cài
        }
    }
}

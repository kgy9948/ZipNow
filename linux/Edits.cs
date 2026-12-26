// 압축 파일 안에서 연 파일: 임시 폴더에 풀어 열고, 고치면 압축 파일에 다시 넣을지 물음 (Windows 판: ../src/Edits.cs). 고친 것은 물어보기 전에 지우거나 덮어쓰지 않음
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    public static class Edits
    {
        const string Tag = "~packrat-from.txt";
        // ~/.cache 에 둠: /run/user · /tmp 는 다시 켜면 비워져, 고친 것을 물어보기 전에 사라질 수 있음
        static string Root => Path.Combine(Kit.CacheDir, "open");
        sealed class Copy { public string Dir, Zip, Entry, File; public long Size, Time; public int Pid; public bool Can; }
        static bool _asking; static readonly HashSet<string> _later = new();

        /// <summary>새 임시 폴더 (열 때마다 새로: 전에 열어 고치던 것을 덮어쓰지 않게)</summary>
        public static string NewDir() { Kit.Private(Root); return Kit.Private(Path.Combine(Root, Guid.NewGuid().ToString("N").Substring(0, 10))); }
        /// <summary>연 파일을 기억. can = 고친 것을 다시 넣을 수 있는 ZIP. 넣을 수 없으면 읽기 전용으로 열어, 고친 것이 모르게 사라지지 않게</summary>
        public static void Track(string dir, string zip, string entry, string file, bool can)
        {
            var f = new FileInfo(file); if (!can) File.SetUnixFileMode(file, File.GetUnixFileMode(file) & ~(UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)); f.Refresh();
            File.WriteAllLines(Path.Combine(dir, Tag), new[] { zip.Replace("\n", "\0"), entry.Replace("\n", "\0"), file.Replace("\n", "\0"), f.Length.ToString(), f.LastWriteTimeUtc.Ticks.ToString(), Environment.ProcessId.ToString(), can ? "1" : "0" });
        }
        static List<Copy> All()
        {
            var r = new List<Copy>(); if (!Directory.Exists(Root)) return r;
            foreach (var d in Directory.GetDirectories(Root)) try { var l = File.ReadAllLines(Path.Combine(d, Tag)); string N(string s) => s.Replace("\0", "\n"); r.Add(new Copy { Dir = d, Zip = N(l[0]), Entry = N(l[1]), File = N(l[2]), Size = long.Parse(l[3]), Time = long.Parse(l[4]), Pid = int.Parse(l[5]), Can = l[6] == "1" }); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or IndexOutOfRangeException) { }
            return r;
        }
        static bool Changed(Copy c) { var f = new FileInfo(c.File); return f.Exists && (f.Length != c.Size || f.LastWriteTimeUtc.Ticks != c.Time); }
        /// <summary>아직 저장하는 중이거나 다른 프로그램이 열고 있음: 리눅스는 파일을 잠그지 않으므로, 방금 바뀌었는지와 내 프로그램들이 열어 둔 파일을 봄</summary>
        static bool Busy(string file)
        {
            var i = new FileInfo(file); if (i.Exists && DateTime.UtcNow - i.LastWriteTimeUtc < TimeSpan.FromSeconds(2)) return true;
            foreach (var p in Directory.EnumerateDirectories("/proc")) if (int.TryParse(Path.GetFileName(p), out int pid) && pid != Environment.ProcessId) try { foreach (var l in new DirectoryInfo(p + "/fd").EnumerateFileSystemInfos()) if (l.LinkTarget == file) return true; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return false;
        }
        static bool Alive(int pid) { if (pid == Environment.ProcessId) return false; try { return (File.ResolveLinkTarget("/proc/" + pid + "/exe", false)?.FullName ?? "").EndsWith("/" + Kit.Meta.Cmd); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; } }
        /// <summary>물어볼 것이 있나 (창을 닫기 전에)</summary>
        public static bool Waiting => All().Any(c => !Alive(c.Pid) && Changed(c));

        /// <summary>고친 파일이 있으면 다시 넣을지 물음 (창으로 돌아왔을 때 · 닫을 때 · 다음에 켰을 때). closing 이면 다 정리. 반환: 닫아도 되는지. saved = 바뀐 ZIP</summary>
        public static async Task<bool> Ask(Visual owner, bool closing, Action<string> saved)
        {
            if (_asking) return !closing; _asking = true;
            try
            {
                foreach (var c in await Task.Run(All))
                {
                    if (Alive(c.Pid)) continue; string name = Path.GetFileName(c.File), zip = Path.GetFileName(c.Zip); bool busy = await Task.Run(() => Busy(c.File));
                    if (!Changed(c)) { if (closing && !busy) Wipe(c); continue; } if (!closing && (_later.Contains(c.Dir) || busy)) continue;   // 아직 저장하는 중이면 다음에
                    bool can = c.Can && File.Exists(c.Zip); string last = closing ? "버리기" : "나중에";
                    int k = can ? await Dialogs.Choose(owner, I18n.F("'{0}' 을(를) 고쳤습니다. {1} 안의 파일도 고친 것으로 바꿀까요?", name, zip), "바꾸기", "따로 저장…", last) : await Dialogs.Choose(owner, I18n.F("{1} 에서 연 '{0}' 을(를) 고쳤지만, 그 압축 파일에는 다시 넣을 수 없습니다. 따로 저장할까요?", name, zip), "따로 저장…", last) is int q && q >= 0 ? q + 1 : -1;
                    if (k == 0) { int i = c.Entry.LastIndexOf('/'); if (!await Ops.Update(owner, c.Zip, new[] { c.File }, i < 0 ? null : c.Entry.Substring(0, i), null, c.Entry)) { if (closing) return false; _later.Add(c.Dir); continue; } Forget(c); saved?.Invoke(c.Zip); if (closing) Wipe(c); continue; }
                    if (k == 1)
                    {
                        if (await Files.Save(owner, "따로 저장…", name, Path.GetDirectoryName(c.Zip)) is { } to) try { string tmp = Disk.Temp(to, ".tmp"); File.Copy(c.File, tmp); File.SetUnixFileMode(tmp, File.GetUnixFileMode(tmp) | UnixFileMode.UserWrite); File.Move(tmp, to, true); Forget(c); if (closing) Wipe(c); continue; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Dialogs.Error(owner, Nix.Say(ex)); }
                        if (closing) return false; _later.Add(c.Dir); continue;
                    }
                    if (closing && k == 2) { Wipe(c); continue; } if (closing) return false; _later.Add(c.Dir);
                }
                return true;
            }
            finally { _asking = false; }
        }
        static void Wipe(Copy c) => Disk.Wipe(c.Dir);
        static void Forget(Copy c) { try { Track(c.Dir, c.Zip, c.Entry, c.File, c.Can); } catch (IOException) { } _later.Remove(c.Dir); }
    }
}

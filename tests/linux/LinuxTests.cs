using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NowKit;

namespace ZipNow
{
    static partial class PackTests
    {
        static int Sh(string cmd, out string o) => Kit.Run("/bin/sh", new[] { "-c", "export LC_ALL=C.UTF-8; cd '" + W + "' && " + cmd }, out o); static string Say(string cmd) { Sh(cmd, out var o); return o.Trim(); }
        const string Perm = "find . ! -name . -printf '%P %y %m %s %l %TY%Tm%Td%TH%TM%.2TS\\n' | sort";   // 이름 · 종류 · 권한 · 크기 · 링크 · 시간

        // ── 권한 · 링크 · 시간이 모든 형식에서 그대로, unzip · tar · 7z 와 견줌 ──
        static void T_Unix()
        {
            Sh("umask 022; mkdir -p u/d/e u/ro; printf hi > u/run.sh; chmod 755 u/run.sh; printf s > u/secret; chmod 600 u/secret; printf r > u/ro/f; chmod 444 u/ro/f; ln -s run.sh u/ln; ln -s d u/dl; ln -s /etc/passwd u/abs; ln -s nowhere u/dead; ln u/secret u/hard; printf w > 'u/한글 & <이름>.txt'; mkfifo pipe; touch -d '2001-02-03 04:05:06' u/run.sh; chmod 750 u/d; touch -d '2010-01-02 03:04:06' u/d/e u/d u/ro", out _);
            string want = Say("cd u && " + Perm); Is("test folder made", want.Contains("run.sh f 755"), want);
            foreach (var ext in Made)
            {
                var r = Archive.Create(P("x" + ext), new[] { P("u") }, 5, null, null, No); Is(ext + ": made", r.Errors.Count == 0 && r.Notes.Count == 0, string.Join("|", r.Errors.Concat(r.Notes))); Archive.Verify(r, null, null, No); Is(ext + ": verified", r.Verified == true, string.Join("|", r.Errors)); string why = Archive.Unsafe(r, P("u"), new string[0]); Is(ext + ": links are in, originals may go", why == null, why);
                Ex(P("x" + ext), P("o" + ext)); string got = Say("cd 'o" + ext + "/u' && " + Perm); Is(ext + ": rights, links, times the same", got == want, Lines(want, got)); if (ext != ".zip" && ext != ".7z") Is(ext + ": hard link kept", Say("stat -c %h 'o" + ext + "/u/hard'") == "2");
                string tool = ext == ".zip" ? "unzip -q x.zip -d t.zip" : ext == ".7z" ? "7z x -ot.7z x.7z >/dev/null" : "mkdir t" + ext + " && tar xpf x" + ext + " -C t" + ext; if (Sh("command -v " + tool.Split(' ')[0].Replace("mkdir", "tar"), out _) != 0) continue; int c = Sh(tool, out var o); got = Say("cd 't" + ext + "/u' && " + Perm); bool nl = ext is ".7z" or ".zip"; if (nl) got = NoLinks(got); if (ext == ".7z") c = 0; Is(ext + ": the usual tool gives the same", c == 0 && got == (nl ? NoLinks(want) : want), c + " " + o + Lines(want, got));
                // 거꾸로: 그 도구가 만든 것을 풀기
                string make = ext == ".zip" ? "zip -qry b.zip u" : ext == ".7z" ? "7z a -snl b.7z u >/dev/null" : "tar caf b" + ext + " u"; if (Sh(make, out o) != 0) { Console.WriteLine("     not made: " + make + " " + o.Trim()); continue; } var x = Ex(P("b" + ext), P("bo" + ext)); got = Say("cd 'bo" + ext + "/u' && " + Perm); if (ext == ".7z") got = NoLinks(got); Is(ext + ": made by the usual tool", x.Errors.Count == 0 && got == (ext == ".7z" ? NoLinks(want) : want), string.Join("|", x.Errors) + Lines(want, got));
            }
            var s = Archive.Create(P("sock.zip"), new[] { P("pipe"), P("u", "run.sh") }, 5, null, null, No); Is("a pipe is named, not packed", s.Errors.Count == 1 && s.Files == 1);
            Sh("chmod 000 u/secret", out _); foreach (var ext in new[] { ".zip", ".7z", ".tar.gz" }) { var r = Archive.Create(P("n" + ext), new[] { P("u") }, 5, null, null, No); Is(ext + ": unreadable file named, rest packed, originals stay", r.Errors.Count is 1 or 2 && r.Files >= 7 && Archive.Unsafe(r, P("u"), new string[0]) != null, r.Errors.Count + "/" + r.Files); }
        }
        /// <summary>7z 명령은 링크의 시간을 두지 않고, 밖을 가리키는 링크는 풀지 않음</summary>
        static string NoLinks(string s) => string.Join("\n", s.Split('\n').Where(l => !l.Contains(" l 777 ")));
        static string Lines(string a, string b) { var x = a.Split('\n').Except(b.Split('\n')); var y = b.Split('\n').Except(a.Split('\n')); return " -" + string.Join(" -", x.Take(4)) + " +" + string.Join(" +", y.Take(4)); }

        // ── 링크로 빠져나가지 않기 · 링크로 이어 둔 압축 파일 · 이미 있던 폴더 ──
        static void T_Links()
        {
            Put("home/precious.txt", "p"); Directory.CreateDirectory(P("dst")); Sh("ln -s ../home dst/jn; mkdir dst/in; ln -s in dst/ok", out _); string z = P("e.zip"); using (var a = new ZipArchive(File.Create(z), ZipArchiveMode.Create)) foreach (var n in new[] { "jn/precious.txt", "ok/x.txt" }) using (var w = new StreamWriter(a.CreateEntry(n).Open())) w.Write("evil");
            var r = Ex(z, P("dst")); Is("link that leads out is not written through", Txt(P("home", "precious.txt")) == "p" && r.Errors.Count == 1); Is("link that stays inside is", Txt(P("dst", "in", "x.txt")) == "evil");
            Sh("ln -s home/precious.txt dst2; mkdir -p tg; ln -s ../home/precious.txt tg/p.txt", out _); string y = P("p.zip"); Mk(y, Put("mk/p.txt", "new")); Ex(y, P("tg")); Is("overwriting a link replaces the link, not what it points to", Txt(P("tg", "p.txt")) == "new" && Txt(P("home", "precious.txt")) == "p" && !Disk.IsLink(P("tg", "p.txt")));
            Sh("mkdir real; mv p.zip real/r.zip; chmod 640 real/r.zip; ln -s real/r.zip l.zip", out _); Zip.Update(P("l.zip"), new[] { Put("mk/q.txt", "q") }, null, null, Level.Normal, null, No); Is("changing a linked ZIP changes the real one", Disk.IsLink(P("l.zip")) && Zip.List(P("real", "r.zip")).Count == 2 && Say("stat -c %a real/r.zip") == "640", Say("ls -l . real"));
            Archive.Create(P("l.zip"), new[] { P("mk", "q.txt") }, 5, null, null, No); Is("making over a link too", Disk.IsLink(P("l.zip")) && Zip.List(P("real", "r.zip")).Count == 1);
            Sh("mkdir -p old/u; chmod 700 old/u; mkdir u; printf 1 > u/f; chmod 755 u", out _); Mk(P("u.zip"), P("u")); Ex(P("u.zip"), P("old")); Is("rights of a folder that was there stay", Say("stat -c %a old/u") == "700");
        }

        // ── 휴지통 ──
        static void T_Bin()
        {
            string t = Path.Combine(Kit.DataHome, "Trash"), a = Put("b/한 글 & 100%.txt", "x"), b = Put("b/a.txt", "1"); Is("may go", Bin.Cannot(a) == null, Bin.Cannot(a)); var e = Bin.Recycle(new[] { a, b }); string c = Put("b/a.txt", "2"); e.AddRange(Bin.Recycle(new[] { c }));
            Is("trashed", e.Count == 0 && !File.Exists(a) && File.ReadAllText(Path.Combine(t, "files", "한 글 & 100%.txt")) == "x" && File.ReadAllText(Path.Combine(t, "files", "a.2.txt")) == "2", string.Join("|", e));
            string i = File.ReadAllText(Path.Combine(t, "info", "한 글 & 100%.txt.trashinfo")); Is("trash record", i.StartsWith("[Trash Info]\nPath=/") && Uri.UnescapeDataString(i.Split('\n')[1].Substring(5)) == a && i.Contains("\nDeletionDate=20"), i); if (Kit.Which("gio") != null) { Sh("gio trash --list", out var g); Console.WriteLine("     gio: " + g.Trim().Replace("\n", " | ")); }
            Sh("ln -s /etc/hosts b/l; mkdir b/d; printf 1 > b/d/f", out _); Is("a link goes itself, a folder with its files", Bin.Recycle(new[] { P("b", "l"), P("b", "d") }).Count == 0 && File.Exists("/etc/hosts") && !Directory.Exists(P("b", "d")) && File.Exists(Path.Combine(t, "files", "d", "f")));
            Is("what isn't mine stays", Bin.Cannot("/etc/hostname") != null && Bin.Recycle(new[] { "/etc/hostname" }).Count == 1 && File.Exists("/etc/hostname")); Is("a mount point can't go", Bin.Cannot("/proc") != null);
            string m = Environment.GetEnvironmentVariable("PACK_MOUNT"); if (m == null) { Console.WriteLine("     other disk: not tested (PACK_MOUNT)"); return; }
            string f = Path.Combine(m, "sub", "other.txt"); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, "o"); e = Bin.Recycle(new[] { f }); string own = Directory.GetDirectories(m, ".Trash-*").FirstOrDefault() ?? ""; Is("other disk: its own trash, relative path", e.Count == 0 && !File.Exists(f) && File.Exists(Path.Combine(own, "files", "other.txt")) && File.ReadAllText(Path.Combine(own, "info", "other.txt.trashinfo")).Contains("\nPath=sub/other.txt\n"), string.Join("|", e));
        }

        // ── 옛 한국어 이름 · 자모로 푼 이름 · 대소문자를 가리지 않는 디스크 ──
        static void T_Names()
        {
            File.WriteAllText(P("m.py"), "import zipfile,sys,tarfile,io,unicodedata\nclass Z(zipfile.ZipInfo):\n def _encodeFilenameFlags(s): return s.filename.encode('cp949'),0\nz=zipfile.ZipFile('kr.zip','w');z.writestr(Z('폴더/한글 문서.txt'),'k');z.writestr(Z('똠방각하.txt'),'t');z.close()\nz=zipfile.ZipFile('mac.zip','w');z.writestr(unicodedata.normalize('NFD','한글 이름.txt'),'m');z.close()\nz=zipfile.ZipFile('case.zip','w')\nfor n in ('A.txt','a.txt','a.TXT'): z.writestr(n,n)\nz.close()\n");
            Is("python made them", Sh("python3 m.py", out var o) == 0, o); Ex(P("kr.zip"), P("kr")); Is("CP949 names", Txt(P("kr", "폴더", "한글 문서.txt")) == "k" && Txt(P("kr", "똠방각하.txt")) == "t", Say("ls -R kr")); if (La.Ok) { Sh("mkdir raw; python3 -c \"open(b'raw/'+'한글.txt'.encode('cp949'),'w').write('g')\"; tar czf kr.tar.gz raw; tar cJf kr.tar.xz raw", out _); foreach (var x in new[] { "gz", "xz" }) { Ex(P("kr.tar." + x), P("krt" + x)); Is("CP949 names in tar." + x, Txt(P("krt" + x, "raw", "한글.txt")) == "g", Say("ls krt" + x + "/raw")); } } Ex(P("mac.zip"), P("mac")); Is("macOS names composed", Txt(P("mac", "한글 이름.txt")) == "m", Say("ls mac"));
            Ex(P("case.zip"), P("case")); Is("names that differ in case are different files", Directory.GetFiles(P("case")).Length == 3); string m = Environment.GetEnvironmentVariable("PACK_CASE"); if (m == null) { Console.WriteLine("     disk that ignores case: not tested (PACK_CASE)"); return; }
            string d = Path.Combine(m, "case"); for (int i = 0; i < 40; i++) { Ex(P("case.zip"), d); int n = Directory.GetFiles(d).Length; Directory.Delete(d, true); if (n != 3) { Is("disk that ignores case, again and again", false, i + ": " + n); break; } }
            var r = Ex(P("case.zip"), d); Is("disk that ignores case: all three kept", Directory.GetFiles(d).Select(File.ReadAllText).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(new[] { "A.txt", "a.TXT", "a.txt" }) && r.Notes.Count == 2, Say("ls '" + d + "'").Replace("\n", " | ") + " · " + string.Join(" | ", r.Notes.Concat(r.Errors)));
        }

        // ── gzip 의 확인 값 · 앞이 깨진 단일 파일 · 새 형식으로 덮기 · 한꺼번에 고치기 ──
        static void T_Checks()
        {
            string d = Path.GetDirectoryName(Put("g/a.txt", string.Join(" ", Enumerable.Range(0, 90000)))); Archive.Create(P("g.tar.gz"), new[] { d }, 0, null, null, No); var b = Raw(P("g.tar.gz")); b[b.Length / 2] ^= 1; File.WriteAllBytes(P("bad.tar.gz"), b); var r = Ex(P("bad.tar.gz"), null, test: true); Is("one bit changed in a tar.gz is noticed", r.Errors.Count > 0); File.WriteAllBytes(P("cut.tar.gz"), Raw(P("g.tar.gz")).SkipLast(6).ToArray()); Is("last bytes of a tar.gz missing", Throws(() => { var q = Ex(P("cut.tar.gz"), null, test: true); if (q.Errors.Count > 0) throw new IOException(q.Errors[0]); }) != null);
            File.Copy(P("g", "a.txt"), P("one.txt")); foreach (var c in new[] { "gzip", "xz", "bzip2", "zstd" }) { string e = c == "gzip" ? "gz" : c == "bzip2" ? "bz2" : c == "zstd" ? "zst" : c; if (Sh(c + " -k one.txt", out _) != 0) { Console.WriteLine("     no " + c); continue; } Ex(P("one.txt." + e), P("s-" + e)); Is(e + ": single file", Raw(P("s-" + e, "one.txt")).SequenceEqual(Raw(P("one.txt")))); b = Raw(P("one.txt." + e)); b[1] ^= 0x55; File.WriteAllBytes(P("h.txt." + e), b); Is(e + ": damaged head is an error, not a file", Throws(() => { var q = Ex(P("h.txt." + e), P("h-" + e)); if (q.Errors.Count > 0) throw new IOException(q.Errors[0]); }) != null); File.WriteAllBytes(P("c.txt." + e), Raw(P("one.txt." + e)).Take(3000).ToArray()); Is(e + ": cut is an error", Throws(() => { var q = Ex(P("c.txt." + e), P("c-" + e)); if (q.Errors.Count > 0) throw new IOException(q.Errors[0]); }) != null && !File.Exists(P("c-" + e, "c.txt"))); }
            Mk(P("six.zip"), Put("s/0.txt", "0")); var fs = Enumerable.Range(1, 8).Select(i => Put("s/" + i + ".txt", i.ToString())).ToList(); Task.WaitAll(fs.Select(f => Task.Run(() => Zip.Update(P("six.zip"), new[] { f }, null, null, Level.Normal, null, No))).ToArray()); Is("eight changes at once all arrive", Zip.List(P("six.zip")).Count == 9, Zip.List(P("six.zip")).Count);
            Archive.Create(P("ow.7z"), new[] { d }, 5, null, null, No); Archive.Create(P("ow.7z"), new[] { P("one.txt") }, 5, null, null, No); Is("7z made over an old one", Archive.Open(P("ow.7z")).FileCount == 1);
        }
    }
}

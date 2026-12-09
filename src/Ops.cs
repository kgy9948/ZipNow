// 화면에서 쓰는 압축 · 풀기 (진행 창 · 충돌 질문 · 암호 · 관리자 권한으로 다시 시도)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    public static class Ops
    {
        public static string ExtractMode => Kit.Get("extract.mode", "smart");
        public static string ConflictMode => Kit.Get("conflict", "ask");
        public static bool OpenAfter => Kit.GetBool("open.after", true);

        static Prog UiProg(Action<double, string> pr)
        {
            var last = DateTime.MinValue;
            return (d, t, cur) =>
            {
                if ((DateTime.Now - last).TotalMilliseconds < 80) return;
                last = DateTime.Now;
                pr(Math.Min(1, d / (double)Math.Max(1, t)), cur);
            };
        }

        static string Speed(OpResult r) => I18n.F("{0}개 · {1} · {2}초", r.Files.ToString("N0"), Kit.Size(r.Bytes), r.Time.TotalSeconds.ToString("0.0"));

        /// <summary>압축. 결과 (취소 = null)</summary>
        public static OpResult CompressUi(IWin32Window owner, IList<string> paths, string ext, int level, string password, string output)
        {
            if (password != null && password.Length == 0) password = null;
            if (password != null && ext != ".zip" && ext != ".7z") ext = ".zip";
            if (password != null && ext == ".7z") ext = ".zip";   // libarchive 는 7z 암호를 만들 수 없음 → ZIP(AES-256)
            output = output ?? Archive.DefaultOutput(paths, ext);
            OpResult res = null;
            bool ok = Dialogs.Progress(owner, I18n.F("압축: {0}", Path.GetFileName(output)), async (pr, ct) =>
            {
                pr(0, "파일 목록을 만드는 중…");
                res = await Task.Run(() => Archive.Create(output, paths, level, password, UiProg(pr), ct));
            });
            if (!ok || res == null) return null;
            if (res.Errors.Count > 0) Dialogs.Info(owner, I18n.F("{0} 을(를) 만들었지만 {1}개 항목을 넣지 못했습니다:\n\n{2}", Path.GetFileName(output), res.Errors.Count, string.Join("\n", res.Errors.Take(15))), I18n.T("압축"));
            return res;
        }

        /// <summary>압축 파일 열기 (암호가 필요하면 물어봄). 실패 = null</summary>
        public static Arc OpenUi(IWin32Window owner, string path)
        {
            Arc a = null; string err = null;
            Dialogs.Progress(owner, I18n.F("여는 중: {0}", Path.GetFileName(path)), async (pr, ct) =>
            {
                pr(-1, "목록을 읽는 중…");
                await Task.Run(() => { try { a = Archive.Open(path); } catch (Exception ex) { err = ex.GetBaseException().Message; } });
            });
            if (a == null && err != null && err.Contains("암호"))
            {
                var pw = Dialogs.Input(owner, I18n.T("암호를 입력하세요"), "", Path.GetFileName(path), true);
                if (string.IsNullOrEmpty(pw)) return null;
                try { a = Archive.Open(path, pw); } catch (Exception ex) { err = ex.GetBaseException().Message; }
            }
            if (a == null) { if (err != null) Dialogs.Error(owner, I18n.F("{0}\n\n{1}", Path.GetFileName(path), I18n.T(err))); return null; }
            if (a.Encrypted && a.Password == null)
            {
                var pw = Dialogs.Input(owner, I18n.T("암호가 걸린 압축 파일입니다. 암호를 입력하세요."), "", Path.GetFileName(path), true);
                if (string.IsNullOrEmpty(pw)) return null;
                a.Password = pw;
            }
            return a;
        }

        /// <summary>풀기. mode = smart · here · folder. names = 고른 항목 (null = 전부)</summary>
        public static OpResult ExtractUi(IWin32Window owner, string path, string mode, string dest, IList<string> names, bool openAfter, Arc arc = null)
        {
            arc = arc ?? OpenUi(owner, path);
            if (arc == null) return null;
            dest = dest ?? Archive.Dest(arc, mode ?? ExtractMode);
            var only = Archive.Selector(names);
            Conflict conflict = ConflictMode == "overwrite" ? Conflict.Overwrite : ConflictMode == "skip" ? Conflict.Skip : ConflictMode == "rename" ? Conflict.Rename : Conflict.Overwrite;
            if (ConflictMode == "ask")
            {
                int c = Archive.Conflicts(arc, dest, only);
                if (c > 0)
                {
                    int k = Dialogs.Choose(owner, I18n.F("{0} 에 같은 이름의 파일이 {1}개 있습니다.", dest, c), "덮어쓰기", "건너뛰기", "이름 바꾸기", "취소");
                    if (k < 0 || k == 3) return null;
                    conflict = (Conflict)k;
                }
            }
            // 쓸 수 없는 위치 (Program Files 등) → 관리자 권한으로 다시 (ZipNow 의 관리자 권한은 이때만)
            if (!CanWrite(dest))
            {
                if (Kit.IsAdmin) { Dialogs.Error(owner, I18n.F("{0} 에 쓸 수 없습니다.", dest)); return null; }
                if (Dialogs.Confirm(owner, I18n.F("{0} 에 쓰려면 관리자 권한이 필요합니다. 관리자 권한으로 다시 풀까요?", dest), "관리자 권한으로", "취소"))
                    Kit.RelaunchElevated("--extract-" + (mode == "folder" ? "folder" : mode == "here" ? "here" : "smart") + " " + Kit.Quote(path));
                return null;
            }
            OpResult res = null;
            bool ok = Dialogs.Progress(owner, I18n.F("풀기: {0}", Path.GetFileName(path)), async (pr, ct) =>
            {
                pr(0, "푸는 중…");
                res = await Task.Run(() => Archive.Extract(arc, dest, names, conflict, UiProg(pr), ct));
            });
            if (!ok || res == null) return null;
            if (res.Errors.Count > 0) Dialogs.Error(owner, I18n.F("{0}개 항목을 풀지 못했습니다:\n\n{1}", res.Errors.Count, string.Join("\n", res.Errors.Take(15).Select(I18n.T))));
            else if (openAfter && OpenAfter) Kit.Open(dest);
            return res;
        }

        /// <summary>ZIP 고치기 (넣기 · 지우기). 성공 = true</summary>
        public static bool UpdateUi(IWin32Window owner, string zip, IList<string> inputs, string folder, IList<string> remove)
        {
            OpResult res = null; string err = null;
            bool ok = Dialogs.Progress(owner, I18n.F(remove != null ? "지우기: {0}" : "넣기: {0}", Path.GetFileName(zip)), async (pr, ct) =>
            {
                pr(0, remove != null ? "다시 쓰는 중…" : "압축하는 중…");
                await Task.Run(() => { try { res = Zip.Update(zip, inputs, folder, remove, Level.Normal, UiProg(pr), ct); } catch (OperationCanceledException) { } catch (Exception ex) { err = ex.GetBaseException().Message; } });
            });
            if (err != null) { Dialogs.Error(owner, I18n.T(err)); return false; }
            if (!ok || res == null) return false;
            if (res.Errors.Count > 0) Dialogs.Info(owner, I18n.F("{0}개 항목을 넣지 못했습니다:\n\n{1}", res.Errors.Count, string.Join("\n", res.Errors.Take(15))), I18n.T("넣기"));
            return true;
        }

        public static OpResult TestUi(IWin32Window owner, Arc arc)
        {
            OpResult res = null;
            if (!Dialogs.Progress(owner, I18n.F("검사: {0}", Path.GetFileName(arc.Path)), async (pr, ct) => { pr(0, "검사하는 중…"); res = await Task.Run(() => Archive.Extract(arc, null, null, Conflict.Skip, UiProg(pr), ct, true)); }) || res == null) return null;
            if (res.Errors.Count == 0) Dialogs.Info(owner, I18n.F("이상 없습니다. {0}", Speed(res)), I18n.T("검사"));
            else Dialogs.Error(owner, I18n.F("문제가 있는 항목 {0}개:\n\n{1}", res.Errors.Count, string.Join("\n", res.Errors.Take(20).Select(I18n.T))));
            return res;
        }

        static bool CanWrite(string dir)
        {
            try
            {
                string d = dir; while (!Directory.Exists(d)) { d = Path.GetDirectoryName(d); if (d == null) return false; }
                string t = Path.Combine(d, ".zipnow-w" + Guid.NewGuid().ToString("N").Substring(0, 6));
                File.WriteAllText(t, ""); File.Delete(t); return true;
            }
            catch { return false; }
        }

        public static string Summary(OpResult r) => Speed(r);
    }
}

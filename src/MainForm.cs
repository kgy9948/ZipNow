using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    /// <summary>끌어다 놓는 곳</summary>
    sealed class DropZone : Control
    {
        bool _over;
        public string Title = "", Hint = "";
        public event Action<string[]> Dropped;
        public DropZone(int w, int h)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent; Size = new Size(w, h); AllowDrop = true; Cursor = Cursors.Hand;
        }
        protected override void OnDragEnter(DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effect = DragDropEffects.Copy; _over = true; Invalidate(); } base.OnDragEnter(e); }
        protected override void OnDragLeave(EventArgs e) { _over = false; Invalidate(); base.OnDragLeave(e); }
        protected override void OnDragDrop(DragEventArgs e) { _over = false; Invalidate(); if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) BeginInvoke(new Action(() => Dropped?.Invoke(f))); base.OnDragDrop(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var t = T.Cur; var g = e.Graphics; Theme.HQ(g);
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var p = Theme.RoundRect(r, T.Dpi(14)))
            {
                using (var b = new SolidBrush(_over ? Color.FromArgb(t.Dark ? 50 : 30, t.Accent) : t.Surface)) g.FillPath(b, p);
                using (var pen = new Pen(_over ? t.Accent : t.Border, T.Dpi(2)) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, p);
            }
            // 상자 + 화살표 그림
            int cx = Width / 2, top = Height / 2 - T.Dpi(58), s = T.Dpi(40);
            using (var pen = new Pen(_over ? t.Accent : t.SubText, T.Dpi(24) / 10f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawRectangle(pen, cx - s / 2, top + s / 3, s, s * 2 / 3);
                g.DrawLine(pen, cx - s / 2, top + s / 3, cx, top + s / 3 + s / 5); g.DrawLine(pen, cx, top + s / 3 + s / 5, cx + s / 2, top + s / 3);
                g.DrawLine(pen, cx, top - s / 6, cx, top + s / 2); g.DrawLine(pen, cx - s / 6, top + s / 3, cx, top + s / 2); g.DrawLine(pen, cx + s / 6, top + s / 3, cx, top + s / 2);
            }
            var tr = new Rectangle(0, top + s + T.Dpi(18), Width, T.Dpi(30));
            TextRenderer.DrawText(g, I18n.T(Title), t.Header, tr, t.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, I18n.T(Hint), t.Font, new Rectangle(T.Dpi(20), tr.Bottom + T.Dpi(4), Width - T.Dpi(40), T.Dpi(44)), t.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        }
    }

    public sealed class MainForm : KitForm
    {
        static Arc _arc;
        static string _pendingOpen;
        static readonly List<(string text, string path)> _recent = new List<(string, string)>();

        public MainForm(string open) : base(1060, 720)
        {
            if (open != null) _pendingOpen = open;
            AddPage("home", "압축 · 풀기", "", BuildHome);
            AddFillPage("browse", "열어 보기", "", BuildBrowse);
            ExtraSettings = BuildMore;
            AddSettingsPage();
            AllowDrop = true;
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) BeginInvoke(new Action(() => HandleDrop(f))); };
            Shown += (s, e) => { if (_pendingOpen != null) { var p = _pendingOpen; _pendingOpen = null; OpenArchive(p); } };
        }

        static readonly string[] LevelNames = { "저장", "빠르게", "보통", "최대" };
        static readonly int[] LevelVals = { 0, 1, 5, 9 };
        static string Fmt { get => Kit.Get("format", ".zip"); set => Kit.Set("format", value); }
        static int Lv { get => (int)Kit.GetNum("level", 5); set => Kit.Set("level", value); }

        // ── 압축 · 풀기 ──
        void BuildHome(FlowLayoutPanel f)
        {
            var t = T.Cur;
            Header(f, "압축 · 풀기", "파일이나 폴더를 놓으면 압축하고, 압축 파일을 놓으면 풉니다. 모든 코어를 써서 빠르게.");
            var dz = new DropZone(T.Dpi(720), T.Dpi(250)) { Title = "여기에 끌어다 놓으세요", Hint = "파일 · 폴더 → 아래 설정대로 압축   ·   압축 파일 → 똑똑하게 풀기" };
            dz.Dropped += HandleDrop;
            dz.Click += (s, e) => PickFiles();
            dz.Margin = new Padding(0, 0, 0, T.Dpi(12));
            f.Controls.Add(dz);
            var b1 = new TButton("파일 고르기…", BtnKind.Normal, ""); b1.Click += (s, e) => PickFiles();
            var b2 = new TButton("폴더 고르기…", BtnKind.Normal, ""); b2.Click += (s, e) => PickFolder();
            var b3 = new TButton("압축 파일 열기…", BtnKind.Primary, ""); b3.Click += (s, e) => PickArchive();
            var row = L.Row(b3, b1, b2); row.Margin = new Padding(0, 0, 0, T.Dpi(12));
            f.Controls.Add(row);

            var c = new TCard("압축 설정", "끌어다 놓거나 탐색기 메뉴로 압축할 때 씁니다");
            var fmts = Tar.Formats();
            var fc = new TCombo(T.Dpi(200), fmts.Select(x => x.name).ToArray());
            fc.SelectedIndex = Math.Max(0, fmts.FindIndex(x => x.ext == Fmt));
            var lv = new TSegment(LevelNames.Select(I18n.T).ToArray()); lv.SelectedIndex = Math.Max(0, Array.IndexOf(LevelVals, Lv) is int i && i >= 0 ? i : 2);
            var pw = new TInput(T.Dpi(200)); pw.Box.UseSystemPasswordChar = true;
            var note = Sub("");
            void Note()
            {
                string e = fmts[Math.Max(0, fc.SelectedIndex)].ext;
                note.Text = I18n.T(e == ".zip" ? "ZIP: 어디서나 열림. 파일마다 다른 코어에서 동시에 압축합니다. 암호를 넣으면 AES-256 (Windows 탐색기로는 못 엶)." :
                    e == ".7z" ? "7z: 압축률이 가장 좋지만 느립니다. 암호는 지원하지 않습니다 (ZIP 으로 만듦)." :
                    e == ".tar.zst" ? "tar.zst: 빠르고 압축률도 좋음. 여러 코어 사용." : e == ".tar.xz" ? "tar.xz: 압축률이 좋고 여러 코어 사용." :
                    "tar 계열: 리눅스 · macOS 와 주고받을 때.");
            }
            fc.SelectedIndexChanged += (s, e) => { Fmt = fmts[fc.SelectedIndex].ext; Note(); };
            lv.SelectedIndexChanged += (s, e) => Lv = LevelVals[Math.Max(0, lv.SelectedIndex)];
            Note();
            Row(c, "형식", fc); Row(c, "압축 수준", lv); Row(c, "암호 (선택)", pw);
            Full(c, note);
            _pw = pw;
            f.Controls.Add(c);

            if (_recent.Count > 0)
            {
                var rc = new TCard("최근 작업");
                foreach (var (text, path) in _recent.AsEnumerable().Reverse().Take(6))
                {
                    var open = new TButton("열기", BtnKind.Normal, ""); var p = path;
                    open.Click += (s, e) => { if (File.Exists(p)) Kit.Reveal(p); else Kit.Open(p); };
                    Full(rc, L.Row(open, L.Text(text, false, 620)));
                }
                f.Controls.Add(rc);
            }
        }
        TInput _pw;

        void PickFiles() { using (var d = new OpenFileDialog { Multiselect = true, Title = I18n.T("압축할 파일") }) if (d.ShowDialog(this) == DialogResult.OK) Compress(d.FileNames); }
        void PickFolder() { using (var d = new FolderBrowserDialog { Description = I18n.T("압축할 폴더") }) if (d.ShowDialog(this) == DialogResult.OK) Compress(new[] { d.SelectedPath }); }
        void PickArchive()
        {
            using (var d = new OpenFileDialog { Title = I18n.T("압축 파일 열기"), Filter = I18n.T("압축 파일") + "|" + string.Join(";", Archive.OpenExts.Select(e => "*" + e)) + "|" + I18n.T("모든 파일") + "|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) OpenArchive(d.FileName);
        }

        void HandleDrop(string[] files)
        {
            if (files.All(Archive.IsArchive)) { foreach (var p in files) Extract(p); return; }
            Compress(files);
        }

        void Compress(IList<string> files)
        {
            var r = Ops.CompressUi(this, files, Fmt, Lv, _pw != null && !_pw.IsDisposed ? _pw.Box.Text : null, null);
            if (r == null) return;
            long size = File.Exists(r.Output) ? new FileInfo(r.Output).Length : 0;
            string msg = I18n.F("{0} 만듦 — {1} → {2} · {3}초", Path.GetFileName(r.Output), Kit.Size(r.Bytes), Kit.Size(size), r.Time.TotalSeconds.ToString("0.0"));
            _recent.Add((msg, r.Output));
            Banner(msg, ("폴더에서 보기", () => Kit.Reveal(r.Output), true), ("닫기", () => Banner(null), false));
            if (Page == "home") RefreshPage();
        }

        void Extract(string path)
        {
            var r = Ops.ExtractUi(this, path, null, null, null, false);
            if (r == null) return;
            string msg = I18n.F("{0} 풀었음 — {1}", Path.GetFileName(path), Ops.Summary(r));
            _recent.Add((msg, r.Output));
            Banner(msg, ("열기", () => Kit.Open(r.Output), true), ("닫기", () => Banner(null), false));
            if (Page == "home") RefreshPage();
        }

        void OpenArchive(string path)
        {
            var a = Ops.OpenUi(this, path);
            if (a == null) return;
            _arc = a;
            ShowPage("browse");
        }

        // ── 열어 보기 ──
        Control BuildBrowse()
        {
            var t = T.Cur;
            var p = new Panel { BackColor = t.Window, Padding = new Padding(T.Dpi(28), T.Dpi(20), T.Dpi(20), T.Dpi(14)), AllowDrop = true };
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = t.Window };
            Header(head, _arc == null ? I18n.T("열어 보기") : Path.GetFileName(_arc.Path), _arc == null ? I18n.T("압축 파일을 열거나 이 창에 끌어다 놓으세요.") : _arc.Path);
            var tools = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = t.Window, Margin = new Padding(0, 0, 0, T.Dpi(10)) };
            head.Controls.Add(tools);
            var open = new TButton("열기…", BtnKind.Normal, ""); open.Click += (s, e) => PickArchive();
            var all = new TButton("모두 풀기", BtnKind.Primary, "");
            var sel = new TButton("고른 항목 풀기…", BtnKind.Normal, "");
            var test = new TButton("검사", BtnKind.Normal, "");
            var addB = new TButton("넣기…", BtnKind.Normal, "");
            var delB = new TButton("지우기", BtnKind.Normal, "");
            var search = new TInput(T.Dpi(200));
            tools.Controls.AddRange(new Control[] { all, sel, test, addB, delB, open, search });
            try { SendMessage(search.Box.Handle, 0x1501, (IntPtr)1, I18n.T("이름으로 찾기")); } catch { }
            var status = new Label { Dock = DockStyle.Bottom, Height = T.Fh(30), ForeColor = t.SubText, BackColor = t.Window, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            var list = new TList { Sortable = true };
            list.Col("이름", 380).Col("크기", 100, 1).Col("압축 크기", 100, 1).Col("비율", 70, 1).Col("수정한 날짜", 140);
            list.SetRowHeight(28);
            var frame = new Panel { Dock = DockStyle.Fill, BackColor = t.Border, Padding = new Padding(1) };
            list.Dock = DockStyle.Fill; frame.Controls.Add(list);
            p.Controls.Add(frame); p.Controls.Add(status); p.Controls.Add(head);
            p.Resize += (s, e) => tools.MaximumSize = new Size(Math.Max(100, p.ClientSize.Width - p.Padding.Horizontal), 0);
            foreach (Control c in new Control[] { p, list })
            {
                c.AllowDrop = true;
                c.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
                c.DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] fs && fs.Length > 0) BeginInvoke(new Action(() => { if (Editable && (fs.Length > 1 || !Archive.IsArchive(fs[0])) && Dialogs.Choose(this, I18n.F("{0}개 항목을 {1} 에 넣을까요, 새 압축 파일로 만들까요?", fs.Length, Path.GetFileName(_arc.Path)), "이 ZIP 에 넣기", "새로 압축") == 0) AddToZip(fs); else if (Archive.IsArchive(fs[0])) OpenArchive(fs[0]); else Compress(fs); })); };
            }
            bool has = _arc != null;
            foreach (var b in new[] { all, sel, test }) b.Enabled = has;
            addB.Enabled = delB.Enabled = Editable;
            search.Enabled = has;
            if (!has) { status.Text = I18n.T("열린 압축 파일이 없습니다"); return p; }

            void Fill()
            {
                string q = search.Box.Text.Trim();
                list.SetRows(_arc.Entries.Where(e => !e.IsDir && (q == "" || e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).Select(e =>
                    new TRow(e, e.Name + (e.Encrypted ? "  🔒" : ""), Kit.Size(e.USize), e.CSize >= 0 ? Kit.Size(e.CSize) : "", e.CSize >= 0 && e.USize > 0 ? (e.CSize * 100 / e.USize) + "%" : "", e.Time == default ? "" : e.Time.ToString("yyyy-MM-dd HH:mm"))
                        .K(e.Name, e.USize, e.CSize, e.USize > 0 ? e.CSize * 100 / e.USize : 0, e.Time)));
            }
            Fill();
            string kind = _arc.Kind == ArcKind.Zip ? (_arc.Native ? "ZIP" : I18n.T("ZIP (tar 로 풂)")) : Path.GetExtension(_arc.Path).TrimStart('.').ToUpperInvariant();
            long packed = _arc.Packed;
            status.Text = I18n.F("{0} · 파일 {1}개 · {2} → {3} ({4}%)", kind, _arc.FileCount.ToString("N0"), Kit.Size(_arc.Total), Kit.Size(packed), _arc.Total > 0 ? packed * 100 / _arc.Total : 100);
            search.Box.TextChanged += (s, e) => Fill();
            all.Click += (s, e) => { var r = Ops.ExtractUi(this, _arc.Path, null, null, null, true, _arc); if (r != null) Banner(I18n.F("풀었음 — {0}", Ops.Summary(r)), ("열기", () => Kit.Open(r.Output), true), ("닫기", () => Banner(null), false)); };
            sel.Click += (s, e) => ExtractSelected(list);
            test.Click += (s, e) => Ops.TestUi(this, _arc);
            addB.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Multiselect = true, Title = I18n.F("{0} 에 넣을 파일", Path.GetFileName(_arc.Path)) })
                    if (d.ShowDialog(this) == DialogResult.OK) AddToZip(d.FileNames);
            };
            delB.Click += (s, e) => DeleteFromZip(list);
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete && Editable) DeleteFromZip(list); };
            list.RowActivated += r => OpenEntry((ZEntry)r.Tag);
            list.RowMenu = r =>
            {
                var m = new ContextMenuStrip();
                m.Items.Add(I18n.T("열기"), null, (s2, e2) => OpenEntry((ZEntry)r.Tag));
                m.Items.Add(I18n.T("고른 항목 풀기…"), null, (s2, e2) => ExtractSelected(list));
                if (Editable) { m.Items.Add(new ToolStripSeparator()); m.Items.Add(I18n.T("ZIP 에서 지우기"), null, (s2, e2) => DeleteFromZip(list)); }
                return m;
            };
            return p;
        }
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        /// <summary>열린 ZIP 을 고칠 수 있는지 (ZipNow 엔진으로 읽는 암호 없는 ZIP)</summary>
        bool Editable => _arc != null && _arc.Kind == ArcKind.Zip && _arc.Native && !_arc.Entries.Any(e => e.Encrypted);

        void Reopen()
        {
            try { _arc = Archive.Open(_arc.Path); } catch (Exception ex) { Dialogs.Error(this, ex.GetBaseException().Message); _arc = null; }
            RefreshPage();
        }

        void AddToZip(IList<string> files)
        {
            if (!Editable) return;
            var path = _arc.Path;
            if (!Ops.UpdateUi(this, path, files, null, null)) return;
            Reopen();
            Banner(I18n.F("{0}개 항목을 {1} 에 넣었습니다", files.Count, Path.GetFileName(path)), ("닫기", () => Banner(null), false));
        }

        void DeleteFromZip(TList list)
        {
            if (!Editable) return;
            var names = list.SelectedRows.Select(r => ((ZEntry)r.Tag).Name).ToList();
            if (names.Count == 0) { Dialogs.Info(this, "지울 항목을 고르세요 (Ctrl · Shift 로 여러 개)."); return; }
            if (!Dialogs.Confirm(this, I18n.F("{0} 에서 {1}개 항목을 지울까요? 되돌릴 수 없습니다.", Path.GetFileName(_arc.Path), names.Count), "지우기", "취소", true)) return;
            var path = _arc.Path;
            if (!Ops.UpdateUi(this, path, null, null, names)) return;
            Reopen();
            Banner(I18n.F("{0} 에서 {1}개 항목을 지웠습니다", Path.GetFileName(path), names.Count), ("닫기", () => Banner(null), false));
        }

        void ExtractSelected(TList list)
        {
            var names = list.SelectedRows.Select(r => ((ZEntry)r.Tag).Name).ToList();
            if (names.Count == 0) { Dialogs.Info(this, "풀 항목을 고르세요 (Ctrl · Shift 로 여러 개)."); return; }
            using (var d = new FolderBrowserDialog { Description = I18n.F("{0}개 항목을 풀 폴더", names.Count), SelectedPath = Path.GetDirectoryName(_arc.Path) })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var r = Ops.ExtractUi(this, _arc.Path, "here", d.SelectedPath, names, true, _arc);
                if (r != null) Banner(I18n.F("풀었음 — {0}", Ops.Summary(r)), ("닫기", () => Banner(null), false));
            }
        }

        /// <summary>항목 하나를 임시 폴더에 풀어서 연결된 프로그램으로 열기</summary>
        void OpenEntry(ZEntry e)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "ZipNow", Math.Abs((_arc.Path + e.Name).GetHashCode()).ToString("x"));
            var r = Ops.ExtractUi(this, _arc.Path, "here", tmp, new[] { e.Name }, false, _arc);
            if (r == null) return;
            var f = Zip.SafeJoin(tmp, e.Name);
            if (f != null && File.Exists(f)) Kit.Open(f);
        }

        // ── 설정 ──
        void BuildMore(FlowLayoutPanel f)
        {
            var c = new TCard("탐색기 연결", "현재 사용자에게만 등록합니다 (관리자 권한 필요 없음)");
            var m = new TCheck("오른쪽 클릭 메뉴 (압축 · 여기에 풀기 · 새 폴더에 풀기)") { Checked = Shell.MenuOn };
            var st = new TCheck("보내기 메뉴에 'ZipNow 로 압축'") { Checked = Shell.SendToOn };
            var ow = new TCheck("'연결 프로그램' 목록에 ZipNow 추가 (.zip · .7z · .rar …)") { Checked = Shell.OpenWithOn };
            m.CheckedChanged += (s, e) => Shell.PrefMenu = m.Checked;
            st.CheckedChanged += (s, e) => Shell.PrefSendTo = st.Checked;
            ow.CheckedChanged += (s, e) => Shell.PrefOpenWith = ow.Checked;
            Full(c, m); Full(c, st); Full(c, ow);
            Full(c, Sub("Windows 11 에서는 오른쪽 클릭 → '더 많은 옵션 표시' 안에 나타납니다. 기본 앱으로 정하려면 Windows 설정 → 기본 앱에서 ZipNow 를 고르세요."));
            f.Controls.Add(c);

            var x = new TCard("풀기");
            var mode = new TCombo(T.Dpi(320), I18n.T("똑똑하게 (맨 위 항목이 여럿이면 새 폴더)"), I18n.T("항상 새 폴더에"), I18n.T("항상 압축 파일이 있는 곳에"));
            mode.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "smart", "folder", "here" }, Ops.ExtractMode));
            mode.SelectedIndexChanged += (s, e) => Kit.Set("extract.mode", new[] { "smart", "folder", "here" }[mode.SelectedIndex]);
            var cf = new TCombo(T.Dpi(320), I18n.T("물어보기"), I18n.T("덮어쓰기"), I18n.T("건너뛰기"), I18n.T("이름 바꾸기"));
            cf.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "ask", "overwrite", "skip", "rename" }, Ops.ConflictMode));
            cf.SelectedIndexChanged += (s, e) => Kit.Set("conflict", new[] { "ask", "overwrite", "skip", "rename" }[cf.SelectedIndex]);
            var oa = new TCheck("탐색기 메뉴로 푼 뒤 폴더 열기") { Checked = Ops.OpenAfter };
            oa.CheckedChanged += (s, e) => Kit.Set("open.after", oa.Checked);
            Row(x, "풀 위치", mode); Row(x, "같은 이름이 있으면", cf); Full(x, oa);
            f.Controls.Add(x);

            var p = new TCard("성능");
            int cores = Environment.ProcessorCount;
            var opts = new List<int> { 0 }; for (int n = 1; n <= cores; n *= 2) opts.Add(n); if (!opts.Contains(cores)) opts.Add(cores);
            var th = new TCombo(T.Dpi(200), opts.Select(n => n == 0 ? I18n.F("자동 ({0}개)", cores) : I18n.F("{0}개", n)).ToArray());
            th.SelectedIndex = Math.Max(0, opts.IndexOf((int)Kit.GetNum("threads", 0)));
            th.SelectedIndexChanged += (s, e) => Kit.Set("threads", opts[th.SelectedIndex] == 0 ? null : (object)opts[th.SelectedIndex]);
            Row(p, "동시에 쓸 코어", th);
            string libs = string.Join(" · ", new[] { (Tar.Lzma, "7z · xz"), (Tar.Zstd, "zstd"), (Tar.Bz2, "bz2") }.Where(x => x.Item1).Select(x => x.Item2));
            var lib = System.Text.RegularExpressions.Regex.Match(Tar.Version, @"libarchive [\d.]+").Value;
            Full(p, Sub(Tar.Available ? I18n.F("ZIP 은 ZipNow 자체 엔진, 그 밖의 형식은 Windows 에 들어 있는 {0} ({1})", lib, libs) : I18n.T("Windows 의 tar 를 찾지 못해 ZIP · gz 만 다룹니다.")));
            f.Controls.Add(p);
        }

        // DevShot 용
        public static void Demo()
        {
            _recent.Clear();
            _recent.Add(("사진 2026.zip 만듦 — 3.8 GB → 3.6 GB · 4.1초", @"C:\Users\Public\사진 2026.zip"));
            _recent.Add(("project-src.tar.zst 만듦 — 812 MB → 96.4 MB · 1.3초", @"C:\Users\Public\project-src.tar.zst"));
            _recent.Add(("드라이버.7z 풀었음 — 214개 · 1.21 GB · 2.2초", @"C:\Users\Public\드라이버"));
            var now = DateTime.Now;
            var es = new List<ZEntry>();
            var rnd = new Random(5);
            foreach (var n in new[] { "프로젝트/README.md", "프로젝트/src/Main.cs", "프로젝트/src/Engine.cs", "프로젝트/src/Ui/Window.cs", "프로젝트/assets/logo.png", "프로젝트/assets/intro.mp4", "프로젝트/docs/설계.pdf", "프로젝트/docs/회의록 2026-11.docx", "프로젝트/build/app.exe", "프로젝트/build/app.dll", "프로젝트/data/sample.csv", "프로젝트/data/large.log" })
            {
                long u = (long)(rnd.NextDouble() * 40_000_000) + 4000;
                bool packed = n.EndsWith(".png") || n.EndsWith(".mp4") || n.EndsWith(".pdf") || n.EndsWith(".docx");
                es.Add(new ZEntry { Name = n, USize = u, CSize = packed ? u : u / (3 + rnd.Next(6)), Time = now.AddDays(-rnd.Next(60)).AddMinutes(-rnd.Next(1000)) });
            }
            // 화면용 가짜 경로 (사용자 이름이 찍히지 않게)
            _arc = new Arc { Path = @"D:\Backup\프로젝트 백업.zip", Kind = ArcKind.Zip, Native = true, Entries = es };
        }
    }
}

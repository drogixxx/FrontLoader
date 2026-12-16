using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("FrontLoader - mod launcher for Ground in Flames")]
[assembly: System.Reflection.AssemblyDescription("Installs, orders and starts mods for Ground in Flames")]
[assembly: System.Reflection.AssemblyProduct("FrontLoader")]
[assembly: System.Reflection.AssemblyCompany("drogonixxx0")]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 drogonixxx0")]
[assembly: System.Reflection.AssemblyVersion("1.4.1.0")]

static class Program
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        L.Load(root);
        if (!File.Exists(Path.Combine(root, @"core\FrontLoader.dll")))
        {
            MessageBox.Show(L.T("Рядом нет папки core. Сначала распакуй архив целиком, а потом запускай.", "The core folder is missing. Unpack the whole archive first."), "FrontLoader");
            return;
        }
        Application.Run(new Window(root));
    }
}

class Window : Form
{
    readonly string _root;
    string _game;
    List<Mod> _mods;
    bool _filling;
    readonly ModList _list = new ModList();
    readonly Label _about = new Label(), _status = new Label();
    readonly Button _play;
    readonly TableLayoutPanel _grid;
    readonly float _aboutRow;
    readonly List<Action> _texts = new List<Action>();       // как заново подписать кнопки на другом языке
    bool _running;

    static Stream Art(string name) => typeof(Window).Assembly.GetManifestResourceStream(name);
    string GameFile => Path.Combine(_root, @"core\game.txt");

    public Window(string root)
    {
        _root = root;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "FrontLoader";
        using (var ico = Art("icon.ico")) Icon = new Icon(ico);
        Font = new Font("Segoe UI", 9.75f);
        BackColor = Look.Back; ForeColor = Look.Ink;
        Look.DarkTitle(this);
        ClientSize = new Size(820, 560);
        MinimumSize = new Size(700, 560);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        var grid = _grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(16) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 226));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        grid.Controls.Add(new PictureBox { Image = Image.FromStream(Art("logo.png")), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(130, 58), Margin = new Padding(0, 0, 0, 12) }, 0, 0);
        var lang = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0), FlowDirection = FlowDirection.RightToLeft };
        Btn(lang, "English", "Русский", Language, 30, 90).Margin = new Padding(0, 0, 4, 0);      // на кнопке язык, который она включит
        grid.Controls.Add(lang, 1, 0);

        _list.Dock = DockStyle.Fill; _list.Margin = new Padding(0, 0, 12, 8);
        _list.Columns.Add("", 290); _list.Columns.Add("", 70); _list.Columns.Add("", 150);
        _list.ItemChecked += (s, e) => { if (_filling || _list.Moving) return; ((Mod)e.Item.Tag).On = e.Item.Checked; Mod.Save(_root, _mods); Describe(); };
        _list.SelectedIndexChanged += (s, e) => { if (!_filling && !_list.Moving) Describe(); };
        _list.Moved += () => { _mods = _list.Items.Cast<ListViewItem>().Select(i => (Mod)i.Tag).ToList(); Mod.Save(_root, _mods); Describe(); };
        grid.Controls.Add(_list, 0, 1);

        _about.Dock = DockStyle.Fill; _about.BackColor = Look.Card; _about.Padding = new Padding(10, 8, 10, 8); _about.Margin = new Padding(0, 0, 12, 8);
        _about.UseMnemonic = false;
        grid.Controls.Add(_about, 0, 2);

        var side = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        _play = Btn(side, "Играть с модами", "Play with mods", Play, 50);
        Look.Primary(_play); _play.Margin = new Padding(0, 0, 0, 16); _play.Font = new Font("Segoe UI Semibold", 12f);
        Btn(side, "Добавить мод (.zip)…", "Add a mod (.zip)…", Add);
        Btn(side, "Удалить мод", "Delete mod", Delete);
        Btn(side, "Выше в списке", "Move up", () => Shift(-1));
        Btn(side, "Ниже в списке", "Move down", () => Shift(1)).Margin = new Padding(0, 0, 0, 16);
        Btn(side, "Открыть папку модов", "Open mods folder", () => Open(Path.Combine(_root, "mods")));
        Btn(side, "Открыть журнал", "Open log", () => Open(Path.Combine(_root, "log.txt")));
        Btn(side, "Список файлов игры", "List game files", ListFiles);
        Btn(side, "Указать, где игра", "Locate the game", Locate);
        grid.Controls.Add(side, 1, 1);
        grid.SetRowSpan(side, 2);

        _status.AutoSize = true; _status.ForeColor = Look.Dim; _status.UseMnemonic = false;
        grid.Controls.Add(_status, 0, 3);
        grid.SetColumnSpan(_status, 2);
        Controls.Add(grid);
        ResumeLayout(true);
        _aboutRow = grid.RowStyles[2].Height;       // уже с учётом масштаба экрана

        DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (s, e) => Install((string[])e.Data.GetData(DataFormats.FileDrop));
        Activated += (s, e) => Fill();      // мод могли положить в папку руками

        _game = File.Exists(GameFile) ? File.ReadAllText(GameFile).Trim() : null;
        if (!Game.IsGame(_game)) _game = Game.Find(_root);
        Fill();
        ShowGame();
    }

    Button Btn(Control to, string ru, string en, Action act, int height = 33, int width = 222)
    {
        var b = new Button { Text = L.T(ru, en), Width = width, Height = height, FlatStyle = FlatStyle.Flat, BackColor = Look.Card, ForeColor = Look.Ink, Margin = new Padding(0, 0, 0, 5), UseMnemonic = false };
        b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = Look.Over; b.FlatAppearance.MouseDownBackColor = Look.Press;
        b.Click += (s, e) => Try(act);
        _texts.Add(() => b.Text = L.T(ru, en));
        to.Controls.Add(b);
        return b;
    }

    void Language()
    {
        L.Switch();
        foreach (var t in _texts) t();
        Fill();
        if (_running) _status.Text = Playing; else if (_play.Enabled || _game == null) ShowGame();
    }

    static string Playing => L.T("Игра запущена с модами.", "The modded game is running.");

    void Try(Action act)
    {
        try { act(); }
        catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    static void Open(string what)
    {
        if (what.EndsWith("log.txt") && !File.Exists(what)) throw new FileNotFoundException(L.T("Журнала пока нет: он появится после первого запуска с модами.", "No log yet: it appears after the first modded start."));
        Process.Start(new ProcessStartInfo(what) { UseShellExecute = true });
    }

    Mod Selected => _list.SelectedItems.Count > 0 ? (Mod)_list.SelectedItems[0].Tag : null;

    void Fill(string select = null)
    {
        select = select ?? Selected?.Id;
        _mods = Mod.Load(_root);
        _filling = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var m in _mods)
        {
            var i = new ListViewItem(new[] { m.Name, m.Version, m.Author }) { Tag = m, Checked = m.On };
            if (Trouble(m) != null) i.ForeColor = Look.Bad;
            _list.Items.Add(i);
            if (m.Id == select) i.Selected = true;
        }
        _list.EndUpdate(); _list.Fit();
        _filling = false;
        Describe();
    }

    string Trouble(Mod m)
    {
        if (m.Problem != null) return m.Problem;
        var miss = m.Requires.Where(r => !_mods.Any(x => x.On && x.Id.Equals(r, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (miss.Length > 0) return L.T("Нужны включённые моды: ", "Needs these mods enabled: ") + string.Join(", ", miss);
        return null;
    }

    void Describe()
    {
        var m = Selected;
        _grid.RowStyles[2].Height = m == null ? 0 : _aboutRow;      // мод не выбран: описания нет, место отдаём списку
        _about.Visible = m != null;
        if (m == null) return;
        if (!_list.Moving && _list.SelectedItems.Count > 0) _list.SelectedItems[0].EnsureVisible();
        var t = new StringBuilder();
        var bad = Trouble(m);
        if (bad != null) t.AppendLine(bad);
        if (m.GameVersion != "" && _game != null && m.GameVersion != Game.Version(_game))
            t.AppendLine(L.T("Сделан для версии игры ", "Made for game version ") + m.GameVersion + L.T(", у тебя ", ", you have ") + Game.Version(_game));
        t.AppendLine(m.About == "" ? L.T("Описания нет.", "No description.") : m.About);
        if (m.HasCode) t.Append(L.T("В моде есть программный код. Ставь такие только от тех, кому доверяешь.", "This mod contains code. Only install it from people you trust."));
        _about.ForeColor = bad != null ? Look.Bad : Look.Ink;
        _about.Text = t.ToString();
    }

    void ShowGame()
    {
        _play.Enabled = _game != null;
        _status.Text = _game == null
            ? L.T("Игра не найдена. Установи её в Steam или нажми «Указать, где игра».", "Game not found. Install it in Steam or press \"Locate the game\".")
            : L.T("Игра ", "Game ") + Game.Version(_game) + ": " + _game + L.T("\nС модами игра не связывается с серверами, вместе можно играть через «Локальную игру». Сохранения отдельные.", "\nWith mods the game never contacts the servers. Play together through \"Local game\". Saves are separate.");
    }

    void Locate()
    {
        using (var d = new OpenFileDialog { Filter = "GroundInFlames.exe|GroundInFlames.exe", Title = L.T("Покажи GroundInFlames.exe", "Select GroundInFlames.exe") })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var dir = Path.GetDirectoryName(d.FileName);
            if (!Game.IsGame(dir)) throw new InvalidDataException(L.T("Это не папка обычной игры.", "This is not the normal game folder."));
            _game = dir;
            File.WriteAllText(GameFile, dir);
            ShowGame();
        }
    }

    void Add()
    {
        using (var d = new OpenFileDialog { Filter = "Zip|*.zip", Multiselect = true })
            if (d.ShowDialog(this) == DialogResult.OK) Install(d.FileNames);
    }

    void Install(string[] paths) => Try(() =>
    {
        string last = null;
        foreach (var p in paths)
            last = Mod.Install(_root, p, id => MessageBox.Show(this, L.T("Мод уже стоит, заменить? ", "Already installed, replace? ") + id, Text, MessageBoxButtons.YesNo) == DialogResult.Yes).LastOrDefault() ?? last;
        Fill(last);
        Mod.Save(_root, _mods);
    });

    void Delete()
    {
        var m = Selected ?? throw new InvalidOperationException(L.T("Сначала выбери мод в списке.", "Select a mod first."));
        if (MessageBox.Show(this, L.T("Удалить мод с диска? ", "Delete this mod from disk? ") + m.Name, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Directory.Delete(m.Folder, true);
        Fill();
        Mod.Save(_root, _mods);
    }

    void Shift(int by)
    {
        var m = Selected ?? throw new InvalidOperationException(L.T("Сначала выбери мод в списке.", "Select a mod first."));
        var i = _mods.IndexOf(m);
        if (i + by < 0 || i + by >= _mods.Count) return;
        _mods.RemoveAt(i);
        _mods.Insert(i + by, m);
        Mod.Save(_root, _mods);
        Fill(m.Id);
    }

    void ListFiles()
    {
        if (_game == null) return;
        var f = Path.Combine(_root, "Game files.txt");
        File.WriteAllLines(f, Game.List(_game), new UTF8Encoding(true));
        Open(f);
    }

    async void Play()
    {
        _play.Enabled = false;
        try
        {
            if (Game.Running(_game)) throw new InvalidOperationException(L.T("Игра с модами уже запущена.", "The modded game is already running."));
            var fatal = Path.Combine(_root, @"core\fatal.txt");
            File.Delete(fatal);
            await Task.Run(() => Game.Prepare(_game, _root,
                size => (bool)Invoke(new Func<bool>(() => MessageBox.Show(this, L.T("Этот диск не умеет ссылки на файлы, нужна копия игры. Место: ", "This disk has no file links, a full copy is needed. Size: ") + (size >> 20) + L.T(" МБ. Продолжить?", " MB. Continue?"), Text, MessageBoxButtons.YesNo) == DialogResult.Yes)),
                n => BeginInvoke(new Action(() => _status.Text = L.T("Готовлю: ", "Preparing: ") + n))));
            _running = true;
            _status.Text = Playing;
            using (var p = Game.Start(_game))
            {
                await Task.Run(() => p.WaitForExit());
                if (File.Exists(fatal)) throw new InvalidOperationException(File.ReadAllText(fatal) + L.T("\n\nПодробности в журнале.", "\n\nSee the log for details."));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!IsDisposed) MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        _running = false;
        if (!IsDisposed) ShowGame();
    }
}

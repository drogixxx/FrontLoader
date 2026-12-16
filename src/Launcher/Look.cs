using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>Вид лаунчера: почти чёрный фон, белые акценты.</summary>
static class Look
{
    public static readonly Color Back = Color.FromArgb(10, 10, 10), Card = Color.FromArgb(22, 22, 22), Over = Color.FromArgb(42, 42, 42), Press = Color.FromArgb(58, 58, 58),
        Ink = Color.FromArgb(235, 235, 235), Dim = Color.FromArgb(140, 140, 140), Accent = Color.White, Bad = Color.FromArgb(255, 115, 100);

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w, int what, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr w, string app, string ids);

    // На старых Windows тёмного заголовка и тёмной прокрутки нет, тогда остаются обычные
    public static void DarkTitle(Form f) => f.HandleCreated += (s, e) => { try { var on = 1; DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { } };
    public static void DarkScroll(Control c, bool on) { try { SetWindowTheme(c.Handle, on ? "DarkMode_Explorer" : null, null); } catch { } }

    /// <summary>Главная кнопка: белая с чёрным текстом, а пока нажать нельзя, серая.</summary>
    public static void Primary(Button b)
    {
        b.ForeColor = Color.Black;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(215, 215, 215);
        b.FlatAppearance.MouseDownBackColor = Color.FromArgb(185, 185, 185);
        void Paint() => b.BackColor = b.Enabled ? Accent : Press;
        b.EnabledChanged += (s, e) => Paint();
        Paint();
    }
}

/// <summary>Список модов с белыми галочками. Стандартный рисует их и выделение цветом Windows.</summary>
class ModList : ListView
{
    public ModList()
    {
        DoubleBuffered = true; OwnerDraw = true;
        View = View.Details; CheckBoxes = true; FullRowSelect = true; HideSelection = false; MultiSelect = false;
        BorderStyle = BorderStyle.None; HeaderStyle = ColumnHeaderStyle.None;
        BackColor = Look.Card; ForeColor = Look.Ink;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Columns.Count == 3) Columns[2].Width = Math.Max(60, ClientSize.Width - Columns[0].Width - Columns[1].Width);
        Fit();
    }

    bool _dark;

    /// <summary>Тёмная тема Windows рисует под строками линии столбцов, поэтому включаем её, только когда строки занимают всё место и нужна прокрутка.</summary>
    public void Fit()
    {
        var full = IsHandleCreated && Items.Count > 0 && Items.Count * GetItemRect(0).Height > ClientSize.Height;
        if (full == _dark) return;
        _dark = full;
        Look.DarkScroll(this, full);
    }

    ListViewItem _drag;

    /// <summary>Строка прямо сейчас переезжает: события списка в это время не про действия человека.</summary>
    public bool Moving { get; private set; }
    /// <summary>Мод отпустили на новом месте.</summary>
    public event Action Moved;
    bool _changed;

    protected override void OnItemDrag(ItemDragEventArgs e)
    {
        base.OnItemDrag(e);
        if (e.Button != MouseButtons.Left) return;
        _drag = (ListViewItem)e.Item; _changed = false;
        Cursor = Cursors.SizeNS;
        BeginInvoke(new Action(() => { if (_drag != null) Capture = true; }));      // сразу нельзя: Windows после этого события сама отпускает мышь
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag != null && (MouseButtons & MouseButtons.Left) == 0) Drop();       // кнопку отпустили за окном
        if (_drag == null || TopItem == null) return;
        var to = TopItem.Index + (int)Math.Floor((e.Y - TopItem.Bounds.Top) / (double)TopItem.Bounds.Height);
        to = Math.Max(0, Math.Min(Items.Count - 1, to));
        if (to != _drag.Index) Put(_drag, to);
    }

    protected override void OnMouseUp(MouseEventArgs e) { Drop(); base.OnMouseUp(e); }

    void Put(ListViewItem i, int to)
    {
        var on = i.Checked;
        Moving = true;
        BeginUpdate();
        Items.Remove(i);
        Items.Insert(to, i);
        i.Checked = on; i.Selected = true; i.Focused = true;
        EndUpdate();
        i.EnsureVisible();
        Moving = false;
        _changed = true;
    }

    void Drop()
    {
        if (_drag == null) return;
        _drag = null; Cursor = Cursors.Default;
        if (_changed) Moved?.Invoke();
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        var r = e.Bounds;
        if (e.ColumnIndex == 0) r.Width = Columns[0].Width;
        var g = e.Graphics;
        using (var b = new SolidBrush(e.Item.Selected ? Look.Over : BackColor)) g.FillRectangle(b, r);
        if (e.ColumnIndex == 0)
        {
            var k = DeviceDpi / 96f;
            var size = (int)(13 * k);
            var box = new Rectangle(r.X + (int)(4 * k), r.Y + (r.Height - size) / 2, size, size);
            if (e.Item.Checked)
            {
                using (var b = new SolidBrush(Look.Accent)) g.FillRectangle(b, box);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = new Pen(Color.Black, 2 * k))
                    g.DrawLines(p, new[] { new PointF(box.X + size * .22f, box.Y + size * .5f), new PointF(box.X + size * .43f, box.Y + size * .72f), new PointF(box.X + size * .8f, box.Y + size * .27f) });
                g.SmoothingMode = SmoothingMode.None;
            }
            else using (var p = new Pen(Look.Dim)) g.DrawRectangle(p, box.X, box.Y, size - 1, size - 1);
            var skip = (int)(23 * k);
            r.X += skip; r.Width -= skip;
        }
        var ink = e.Item.ForeColor == Look.Bad ? Look.Bad : e.ColumnIndex == 0 ? Look.Ink : Look.Dim;
        TextRenderer.DrawText(g, e.SubItem.Text, Font, r, ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

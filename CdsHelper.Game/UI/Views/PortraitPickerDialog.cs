using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CdsHelper.Game.Local.Helpers;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 초상화를 보면서 고르는 창 — 커스텀 발견물 · 추가 퀘스트의 대사 화자 얼굴을 고른다(요청). 원본에 없는 것이다.
/// </summary>
/// <remarks>
/// 남자 · 여자 벌(MALE.CDS · FEMALE.CDS)과 앱에 실린 얼굴(9000~, <c>asset/face</c>)을 늘어놓는다. 누르면 고르고, 두 번 누르면 바로 넣는다.
/// 「초상화 넣기」로 이 PC 에 더한 얼굴은 다른 PC 에 없으니 공유할 발견물에는 원본 얼굴이나 앱에 실린 얼굴을 쓰라고 알린다.
/// </remarks>
public sealed class PortraitPickerDialog : GameWindow
{
    private const double CellPad = 4;

    private readonly WrapPanel _sheet = new() { Margin = new Thickness(6) };
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _status = new() { Margin = new Thickness(10, 4, 10, 4), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _name = new() { Width = 200, Margin = new Thickness(0, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox _find = new() { Width = 70, Margin = new Thickness(0, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Image _preview = new() { Width = Portraits.Width * 2, Height = Portraits.Height * 2, Margin = new Thickness(10) };
    private readonly Portraits? _faces;
    private bool _female;
    private int _picked = -1;
    private Border? _pickedCell;
    private bool _ok;

    private static readonly Brush PickedBrush = Brushes.OrangeRed;

    private PortraitPickerDialog(Portraits? faces, string name, (bool Female, int Id)? current)
    {
        _faces = faces;
        Title = "초상화 고르기";
        Width = 980;
        Height = 720;
        Background = Brushes.White;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _name.Text = name;
        var male = new RadioButton { Content = "남자", IsChecked = current is not { Female: true }, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        var female = new RadioButton { Content = "여자", IsChecked = current is { Female: true }, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        _female = current is { Female: true };
        male.Checked += (_, _) => { _female = false; Fill(); };
        female.Checked += (_, _) => { _female = true; Fill(); };
        var go = new Button { Content = "번호로 가기", Padding = new Thickness(10, 2, 10, 2) };
        go.Click += (_, _) => { if (int.TryParse(_find.Text.Trim(), out int n)) Pick(n, scroll: true); };
        _find.KeyDown += (_, e) => { if (e.Key == Key.Enter && int.TryParse(_find.Text.Trim(), out int n)) Pick(n, scroll: true); };

        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 8, 10, 4) };
        top.Children.Add(new TextBlock { Text = "화자 이름", FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        top.Children.Add(_name);
        top.Children.Add(male);
        top.Children.Add(female);
        top.Children.Add(_find);
        top.Children.Add(go);

        var ok = new Button { Content = "넣기", Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Content = "취소", Padding = new Thickness(14, 2, 14, 2), IsCancel = true };
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 4, 10, 10) };
        bottom.Children.Add(ok);
        bottom.Children.Add(cancel);

        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _sheet };
        var side = new StackPanel { Width = Portraits.Width * 2 + 20 };
        side.Children.Add(_preview);

        var page = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(side, Dock.Right);
        page.Children.Add(top);
        page.Children.Add(bottom);
        page.Children.Add(_status);
        page.Children.Add(side);
        page.Children.Add(_scroll);
        Content = page;

        Loaded += (_, _) =>
        {
            Fill();
            if (current is { } c) Pick(c.Id, scroll: true);
            _name.Focus();
        };
    }

    /// <summary>
    /// 창을 띄워 고르게 한다. 고른 (여자인지, 얼굴 번호, 화자 이름), 취소했으면 null.
    /// </summary>
    public static (bool Female, int Id, string Name)? Pick(Window owner, Portraits? faces, string name = "", (bool Female, int Id)? current = null)
    {
        var window = new PortraitPickerDialog(faces, name, current) { Owner = owner };
        window.ShowDialog();
        return window._ok && window._picked >= 0 ? (window._female, window._picked, window._name.Text.Trim()) : null;
    }

    /// <summary>
    /// 장면 칸(대사 줄들)의 커서 줄에 초상화를 붙인다 — 커서 줄이 대사(또는 「[물음]」)면 그 줄의 화자 · 얼굴을 바꾸고,
    /// 아니면 커서 줄 뒤에 「화자(남 123): 」 줄을 새로 넣는다. 알릴 말을 낸다(취소했으면 null).
    /// </summary>
    public static string? ApplyToLine(Window owner, TextBox scene, Portraits? faces)
    {
        string text = scene.Text.Replace("\r\n", "\n");
        var lines = text.Split('\n').ToList();
        int caret = Math.Min(scene.CaretIndex, text.Length);
        int row = text.Length == 0 ? -1 : text.AsSpan(0, caret).Count('\n');
        string raw = row >= 0 && row < lines.Count ? lines[row].Trim() : "";
        string prefix = raw.StartsWith("[물음]") ? "[물음] " : "";
        string rest = prefix.Length > 0 ? raw["[물음]".Length..].Trim() : raw;
        bool spoken = rest.Length > 0 && (prefix.Length > 0 || !rest.StartsWith('['));

        var now = spoken ? UserDiscoveries.ParseSpoken("say", rest) : null;
        if (Pick(owner, faces, now?.Speaker ?? "", UserDiscoveries.FaceOf(now?.Face)) is not var (female, id, name)) return null;
        string face = $"{(female ? 'f' : 'm')}{id}";
        if (spoken && now != null)
        {
            lines[row] = prefix + UserDiscoveries.SpokenText(now with { Speaker = name.Length > 0 ? name : null, Face = face });
            scene.Text = string.Join("\n", lines);
            return Lang.T("그 줄에 초상화를 붙였습니다 — 「저장」을 눌러 주세요.");
        }
        string line = UserDiscoveries.SpokenText(new("say", name.Length > 0 ? name : null, "", face)).TrimEnd();
        int end = text.IndexOf('\n', Math.Max(0, caret));
        int at;
        if (end < 0)
        {
            string head = text.TrimEnd('\n');
            scene.Text = head + (head.Length > 0 ? "\n" : "") + line + " ";
            at = scene.Text.Length;
        }
        else
        {
            scene.Text = text.Insert(end + 1, line + " \n");
            at = end + 1 + line.Length + 1;
        }
        scene.Focus();
        scene.CaretIndex = at;
        return Lang.T("초상화 줄을 넣었습니다 — 「:」 뒤에 대사를 적고 「저장」을 눌러 주세요.");
    }

    /// <summary>앱에 실린 얼굴 번호들(9000~) — 그림 파일이 있는 것만.</summary>
    private IEnumerable<int> ShippedFaces()
    {
        var seen = new SortedSet<int>();
        string prefix = _female ? "female-" : "male-";
        foreach (string dir in new[] { Path.Combine(AppContext.BaseDirectory, "asset", "face"), Portraits.UserFaceFolder })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string file in Directory.GetFiles(dir, prefix + "*.png"))
                if (int.TryParse(Path.GetFileNameWithoutExtension(file)[prefix.Length..], out int id) && id >= Portraits.ShippedBase)
                    seen.Add(id);
        }
        return seen;
    }

    private void Fill()
    {
        _sheet.Children.Clear();
        _pickedCell = null;
        if (_faces is not { } faces) { _status.Text = Lang.T("초상화를 읽지 못했습니다 — 게임 안에서 창을 열어 주세요."); return; }
        int count = _female ? faces.FemaleCount : faces.MaleCount;
        foreach (int face in Enumerable.Range(0, count).Concat(ShippedFaces()))
            if (faces.TryGetBgra(face, _female) is { } px) _sheet.Children.Add(Cell(face, px));
        _status.Text = Lang.T("누르면 고르고, 두 번 누르면 바로 넣습니다. 9000 번부터는 앱에 실린 얼굴입니다."
                              + " 「초상화 넣기」로 이 PC 에 더한 얼굴은 다른 PC 에는 없으니, 공유할 것에는 원본 얼굴이나 앱에 실린 얼굴을 써 주세요.");
        if (_picked >= 0) Pick(_picked, scroll: false);
    }

    private UIElement Cell(int face, uint[] px)
    {
        var bmp = Portraits.Bitmap(px);
        bmp.Freeze();
        var image = new Image { Source = bmp, Width = Portraits.Width, Height = Portraits.Height };
        RenderOptions.SetBitmapScalingMode(image, Portraits.Scaling(image.Source));
        var box = new StackPanel();
        box.Children.Add(image);
        box.Children.Add(new TextBlock
        {
            Text = face.ToString(),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0),
        });
        var cell = new Border
        {
            Child = box, Tag = face, Margin = new Thickness(CellPad), Padding = new Thickness(2),
            BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent, Cursor = Cursors.Hand,
        };
        cell.MouseLeftButtonDown += (_, e) =>
        {
            Pick(face, scroll: false);
            if (e.ClickCount >= 2) Accept();
        };
        return cell;
    }

    private void Pick(int face, bool scroll)
    {
        var cell = _sheet.Children.OfType<Border>().FirstOrDefault(b => b.Tag is int f && f == face);
        if (cell == null) { _status.Text = Lang.T($"{face} 번 얼굴은 없습니다."); return; }
        if (_pickedCell != null) _pickedCell.BorderBrush = Brushes.Transparent;
        _pickedCell = cell;
        cell.BorderBrush = PickedBrush;
        _picked = face;
        _find.Text = face.ToString();
        if (_faces?.TryGetBgra(face, _female) is { } px)
        {
            var bmp = Portraits.Bitmap(px);
            bmp.Freeze();
            _preview.Source = bmp;
            RenderOptions.SetBitmapScalingMode(_preview, Portraits.Scaling(bmp));
        }
        if (scroll) cell.BringIntoView();
    }

    private void Accept()
    {
        if (_picked < 0) { _status.Text = Lang.T("얼굴을 골라 주세요."); return; }
        if (_name.Text.Trim().Length > DisevScript.FaceNameLimit)
        {
            _status.Text = Lang.T($"화자 이름은 {DisevScript.FaceNameLimit}자까지입니다.");
            return;
        }
        _ok = true;
        Close();
    }
}

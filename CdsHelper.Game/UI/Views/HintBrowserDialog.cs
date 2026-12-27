using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CdsHelper.Game.Engine.Town;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Game.Local.Settings;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 모드 「향상된 힌트 보기」 — 취득 힌트를 <b>왼쪽 목록</b>에 늘어놓고, 한 줄을 누르면 그 이야기를 <b>오른쪽</b>에 곧바로 편다.
/// </summary>
/// <remarks>
/// 원본은 목록에서 한 줄을 고르고 결정을 눌러야 파란 판(<see cref="HintDetailDialog"/>)이 뜨고, 닫으면 목록으로 되돌아온다.
/// 여러 힌트를 훑어보기 번거로워 모드 창처럼 목록과 설명을 한 창에 나란히 둔다. 고르는 것만 바뀌고 목록(살아 있는 힌트)과
/// 글(힌트 표의 글 · 부관의 평)은 원본 창과 같다. 모드를 끄면 원본 창으로 돌아간다.
/// </remarks>
public sealed class HintBrowserDialog : GameWindow
{
    /// <summary>목록 칸과 설명 칸의 너비, 두 칸의 높이.</summary>
    private const double ListWidth = 250, DetailWidth = 340, PaneHeight = 340;

    /// <summary>고른 줄 바탕.</summary>
    private static readonly Brush Picked = Frozen(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF));

    /// <summary>커서가 올라간 줄 바탕.</summary>
    private static readonly Brush Hover = Frozen(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private readonly Engine.Game _game;
    private readonly IReadOnlyList<int> _ids;
    private readonly List<Border> _rows = [];
    private readonly FrameworkElement _scroll;
    private int _at = -1;

    private readonly TextBlock _head = new()
    {
        Foreground = GameUi.Text,
        FontWeight = FontWeights.Bold,
        FontSize = 16,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 4),
    };

    private readonly TextBlock _facts = new()
    {
        Foreground = GameUi.Text,
        FontSize = 12.5,
        Opacity = 0.75,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 10),
    };

    private readonly TextBlock _body = new()
    {
        Foreground = GameUi.Text,
        FontSize = 14,
        LineHeight = 22,
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>설명 아래 출전 — 그 힌트가 실린 책의 제목과 저자.</summary>
    private readonly TextBlock _source = new()
    {
        Foreground = GameUi.Text,
        FontSize = 12.5,
        Opacity = 0.75,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Right,
        Margin = new Thickness(0, 12, 0, 0),
    };

    /// <summary>출전 아래 — 이 힌트를 받아 줄 후원자의 얼굴 줄과 그 머리글(요청).</summary>
    private readonly TextBlock _patronHead = new()
    {
        Foreground = GameUi.Text,
        FontSize = 12.5,
        Opacity = 0.75,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 14, 0, 6),
    };

    private readonly StackPanel _patrons = new() { Orientation = Orientation.Horizontal };

    /// <summary>얼굴 타원의 크기와 사이, 한 줄에 서는 수 — 초상화(80x96)와 같은 비라 얼굴이 안 잘린다.</summary>
    private const double FaceWidth = 40, FaceHeight = 48, FaceGap = 4;
    private const int MaxFaces = 7;

    private HintBrowserDialog(Engine.Game game, IReadOnlyList<int> ids, int start)
    {
        _game = game;
        _ids = ids;
        Title = "취득 힌트 일람";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = GameUi.Back;

        var list = new StackPanel();
        for (int i = 0; i < ids.Count; i++) list.Children.Add(Row(i));

        // 굴림대는 게임 것(화살표 조각 + 손잡이, GameUi.Scroller)이다 — 윈도 기본 막대가 판 위에서 튀었다.
        _scroll = GameUi.Scroller(list, PaneHeight);
        _scroll.Width = ListWidth;
        _scroll.Height = PaneHeight;
        _scroll.Margin = new Thickness(12, 10, 8, 4);

        var detail = new StackPanel();
        detail.Children.Add(_head);
        detail.Children.Add(_facts);
        detail.Children.Add(_body);
        detail.Children.Add(_source);
        detail.Children.Add(_patronHead);
        detail.Children.Add(_patrons);

        var side = new Border
        {
            Width = DetailWidth,
            Height = PaneHeight,
            Margin = new Thickness(0, 10, 12, 4),
            Padding = new Thickness(12, 10, 12, 10),
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)),
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(1),
            Child = GameUi.Scroller(detail, PaneHeight - 22),
        };

        var body = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(_scroll);
        body.Children.Add(side);

        var title = GameUi.TitleBar("취득 힌트 일람", Close);
        GameUi.EnableDrag(this, title);

        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(body);
        stack.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 12),
            Children = { new GameButton("닫기", Close, width: 110) },
        });

        Content = new Border
        {
            Background = GameUi.Back,
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(2),
            Margin = new Thickness(4),
            Child = stack,
        };

        KeyDown += OnKey;
        MouseRightButtonUp += (_, _) => Close();
        Select(start);
        // 자리를 잡기 전에는 굴림이 안 듣는다 — 뜬 뒤에 고른 줄이 보이게 한 번 더 굴린다.
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => { if (_at >= 0 && _at < _rows.Count) _rows[_at].BringIntoView(); },
                                                   System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>목록 한 줄 — 왼쪽 이름, 오른쪽 갈래.</summary>
    private Border Row(int index)
    {
        int id = _ids[index];
        string category = _game.Hints?.Find(id) is { } hint ? _game.Hints.CategoryOf(hint.Category) : "";

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = new TextBlock
        {
            Text = _game.HintName(id),
            Foreground = GameUi.Text,
            FontSize = 14,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var right = new TextBlock
        {
            Text = category,
            Foreground = GameUi.Text,
            FontSize = 12.5,
            Opacity = 0.7,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(right, 1);
        grid.Children.Add(name);
        grid.Children.Add(right);

        var row = new Border
        {
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 0, 1),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = grid,
        };
        row.MouseEnter += (_, _) => { if (index != _at) row.Background = Hover; };
        row.MouseLeave += (_, _) => { if (index != _at) row.Background = Brushes.Transparent; };
        row.MouseLeftButtonDown += (_, e) => { Select(index); e.Handled = true; };
        _rows.Add(row);
        return row;
    }

    /// <summary>그 줄을 고르고 오른쪽에 편다.</summary>
    private void Select(int index)
    {
        if (index < 0 || index >= _ids.Count) return;
        if (_at >= 0 && _at < _rows.Count) _rows[_at].Background = Brushes.Transparent;
        _at = index;
        _rows[index].Background = Picked;
        _rows[index].BringIntoView();

        var player = _game.Player;
        int id = _ids[index];
        if (_game.Hints?.Find(id) is not { } hint)
        {
            _head.Text = _game.HintName(id);
            _facts.Text = "";
            _body.Text = "";
            _source.Text = "";
            _patrons.Children.Clear();
            _patronHead.Visibility = Visibility.Collapsed;
            return;
        }

        string category = _game.Hints.CategoryOf(hint.Category);
        _head.Text = category.Length > 0 ? $"{hint.Name}({category})" : hint.Name;
        // 등급 · 자금 · 기한은 정보 제공 등급 「일반」부터 — 「기본」은 원본 판처럼 이름과 이야기뿐이다.
        var facts = new List<string>();
        if (Local.Settings.GameSettings.Shows(Local.Settings.GameSettings.InfoNormal))
            facts.AddRange([$"등급 {hint.Grade}", $"자금 {hint.Funds:N0}", $"기한 {hint.Deadline}년"]);
        // 원본 판 아래 말 창에 뜨던 부관의 평(「발견할 수 있을 것 같습니다」 따위)은 안 붙인다 — 훑어보는 데 거슬린다는 요청.
        // 지금 좇는 계약만은 알 만하니 기한 줄 끝에 단다.
        if (player.Contract?.Hint == hint.Id) facts.Add("현재 계약중");
        // 가리키는 발견물은 「상세」부터(HintDiscoveryNames 가 등급을 본다).
        if (_game.HintDiscoveryNames(hint.Id) is { Length: > 0 } finds) facts.Add($"발견물 {finds}");
        _facts.Text = string.Join(" · ", facts);
        _facts.Visibility = facts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _body.Text = hint.Text;

        // 출전 — 그 힌트를 펼침면에 담은 책. 어느 책으로 얻었는지는 안 적어 두므로 실린 책을 다 든다.
        // 술집 · 후원자처럼 책 밖에서만 얻는 힌트는 줄이 없다. 같은 책이 말(언어)만 달리 여러 권 있어도 한 줄로 든다.
        var books = _game.Books?.Books.Where(b => b.Hints.Contains(hint.Id)).ToList() ?? [];
        _source.Text = string.Join(Environment.NewLine,
            // 책 이름 · 저자는 따로 번역해 잇는다 — 이은 글은 번역표에 없다.
            books.Select(b => b.Author.Length > 0 ? $"『{Lang.T(b.Title)}』 {Lang.T(b.Author)}" : $"『{Lang.T(b.Title)}』").Distinct());
        _source.Visibility = books.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowPatrons(hint);
    }

    /// <summary>
    /// 그 힌트를 받아 줄 후원자의 얼굴을 지금 자리에서 가까운 순으로 한 줄 세운다(<see cref="PatronFinder"/>).
    /// 커서를 올리면 이름 · 도시와 취향이 뜬다. 벌써 계약한 힌트는 줄이 없다.
    /// </summary>
    private void ShowPatrons(HintTable.Hint hint)
    {
        _patrons.Children.Clear();
        bool contracted = _game.Player.Contract?.Hint == hint.Id;
        _patronHead.Visibility = contracted ? Visibility.Collapsed : Visibility.Visible;
        if (contracted) return;

        var found = PatronFinder.For(_game, hint, WorldMapWindow.Current?.HereCell);
        _patronHead.Text = PatronFinder.TooBig(_game, hint) ? "명성이 모자라 아직 후원받을 수 없는 이야기입니다"
                         : found.Count == 0 ? "지금 후원해 줄 만한 스폰서가 없습니다"
                         : "후원해 줄 만한 스폰서";
        foreach (var s in found.Take(MaxFaces)) _patrons.Children.Add(Face(s, hint.Category));
    }

    /// <summary>후원자 얼굴 타원 하나. 그림을 못 읽으면 빈 타원이다.</summary>
    private FrameworkElement Face(SponsorTable.Sponsor s, int category)
    {
        Brush fill = GameUi.Back;
        if (_game.Faces?.TryGetBgra(s.Face, s.IsFemale) is { } px)
        {
            var art = Portraits.Bitmap(px);
            // 초상화를 통째로 채운다 — 네모로 잘라 동그라미에 넣으니 이마와 턱이 잘렸다.
            fill = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(fill, BitmapScalingMode.HighQuality);
        }
        var face = new System.Windows.Shapes.Ellipse
        {
            Width = FaceWidth,
            Height = FaceHeight,
            Margin = new Thickness(0, 0, FaceGap, 0),
            Fill = fill,
            Stroke = GameUi.Text,
            StrokeThickness = 1.2,
            ToolTip = Tip(s, category),
        };
        // 올리자마자 뜨고, 올려 둔 동안 안 사라진다(요청).
        ToolTipService.SetInitialShowDelay(face, 0);
        ToolTipService.SetShowDuration(face, int.MaxValue);
        return face;
    }

    /// <summary>얼굴에 커서를 올리면 뜨는 말풍선 — 윗줄에 이름 · 도시, 아랫줄에 취향(지금 힌트의 갈래는 굵게). 윈도 흰 말풍선 대신 게임 판 빛깔이다(요청).</summary>
    private ToolTip Tip(SponsorTable.Sponsor s, int category)
    {
        var likes = Enumerable.Range(0, Persuasion.Categories).Where(c => Persuasion.Likes(s.Tastes, c))
                              .Select(c => (Id: c, Name: Lang.T(_game.Hints?.CategoryOf(c) ?? ""))).Where(l => l.Name.Length > 0);
        var lines = new StackPanel();
        lines.Children.Add(new TextBlock
        {
            Text = $"{Lang.T(s.Name)} · {Lang.T(_game.CityName(s.City))}",
            Foreground = GameUi.Text,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
        });
        var tastes = new TextBlock
        {
            Foreground = GameUi.Text,
            FontSize = 13,
            Opacity = 0.8,
            Margin = new Thickness(0, 3, 0, 0),
        };
        tastes.Inlines.Add($"{Lang.T("취향")}: ");
        foreach (var (id, name) in likes)
        {
            if (tastes.Inlines.Count > 1) tastes.Inlines.Add(" · ");
            tastes.Inlines.Add(new System.Windows.Documents.Run(name) { FontWeight = id == category ? FontWeights.Bold : FontWeights.Normal });
        }
        lines.Children.Add(tastes);
        return new ToolTip
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HasDropShadow = false,
            // 커서에 글이 가리지 않게 오른쪽 아래로 띄운다(요청).
            Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse,
            HorizontalOffset = 16,
            VerticalOffset = 16,
            Content = new Border
            {
                Background = GameUi.Back,
                BorderBrush = GameUi.Text,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 7),
                Child = lines,
            },
        };
    }

    /// <summary>화면 밖 시험 — 고른 줄 번호와 이름, 그 줄이 목록 칸 안에 보이는지.</summary>
    internal string PickedForTest()
    {
        double top = _rows[_at].TranslatePoint(new Point(0, 0), _scroll).Y;
        return $"고른 줄 {_at + 1}/{_ids.Count} [{_head.Text}] · 보임 {top >= 0 && top + _rows[_at].ActualHeight <= _scroll.ActualHeight}";
    }

    /// <summary>화면 밖 시험 — 첫 얼굴의 말풍선 알맹이를 이 창 아래쪽에 붙여 보인다(말풍선은 제 창이라 사진에 안 잡힌다).</summary>
    internal void PinTipForTest()
    {
        if (_patrons.Children.OfType<FrameworkElement>().FirstOrDefault()?.ToolTip is not ToolTip { Content: UIElement body } tip) return;
        tip.Content = null;
        _patrons.Children.Clear();   // 얼굴 뒤에 붙이면 창 끝에서 잘린다
        _patrons.Children.Add(body);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (GameUi.Arrow(e.Key))
        {
            case Key.Escape: Close(); break;
            case Key.Up: Select(Math.Max(0, _at - 1)); break;
            case Key.Down: Select(Math.Min(_ids.Count - 1, _at + 1)); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// 살아 있는 힌트를 띄운다. 없으면 원본처럼 「설득 가능한 힌트가 없습니다」.
    /// </summary>
    /// <param name="start">처음에 골라 둘 줄.</param>
    public static void Show(Window owner, Engine.Game game, IReadOnlyList<int> ids, int start = 0)
    {
        if (ids.Count == 0)
        {
            NoticeDialog.Show(owner, "설득 가능한 힌트가 없습니다");
            return;
        }
        new HintBrowserDialog(game, ids, start) { Owner = owner }.ShowDialog();
    }

    /// <summary>모드 「향상된 힌트 보기」가 켜졌는지.</summary>
    public static bool IsOn(Support.Local.Models.Player player) => GameSettings.HintBrowser;
}

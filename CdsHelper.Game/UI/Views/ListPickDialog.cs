using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdsHelper.Game.Local.Helpers;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 줄을 늘어놓고 하나를 고르게 하는 <b>목록 창</b> — 「취득 힌트 일람」에서 시작했지만 게임 로드 · 조선소 ·
/// 자동항해 · 아이템 고르기 따위도 다 이 창을 쓴다. 그래서 힌트 이름(HintListDialog)을 떼었다.
/// </summary>
/// <remarks>
/// 원본도 창 하나를 두 군데에서 쓴다. 고르는 쪽(<see cref="Pick"/>)은 EXE 의
/// <c>0x004769A0</c> 이 하는 일 그대로다 — 목록을 띄우고 고른 힌트 번호를 내며,
/// 중단하면 -1 이다. 힌트는 책을 읽으면 는다(볼트 <c>20.분석-도서관 책과 책등 색</c>).
/// </remarks>
public sealed class ListPickDialog : GameWindow
{
    /// <summary>목록 칸의 폭과 가장 높은 자리. 원본 갈무리에서 잰 값이다.</summary>
    /// <remarks>
    /// 글자 높이를 자로 삼아 원본과 대 보면 판이 <b>한 뼘 넓었다</b> — 제목 글씨 폭에 견준
    /// 판 폭이 원본은 4.8배인데 우리는 5.4배였다. 300 에서 264 로 줄여 맞췄다.
    /// </remarks>
    private const double ListWidth = 264, ListMaxHeight = 280;

    /// <summary>고른 줄의 바탕. 원본 갈무리에서 집은 파랑이다.</summary>
    private static readonly Brush PickFill = Frozen(Color.FromRgb(0x43, 0x56, 0x7A));

    /// <summary>고른 줄의 테. 바탕보다 훨씬 짙은 남색이다.</summary>
    private static readonly Brush PickEdge = Frozen(Color.FromRgb(0x05, 0x06, 0x09));

    /// <summary>
    /// 도드라진 줄의 바탕 <c>#DEC6AD</c> — 설득의 「제안 선택」에서 후원자가 좋아하는 갈래인 힌트다.
    /// </summary>
    /// <remarks>게임 창에는 없는 표시다. 종이색보다 한 톤 짙은 갈색이라 검은 글씨가 그대로 읽힌다.</remarks>
    private static readonly Brush MarkFill = Frozen(Color.FromRgb(0xDE, 0xC6, 0xAD));

    /// <summary>줄마다 도드라지게 칠할지. 없으면 어느 줄도 안 칠한다.</summary>
    private readonly IReadOnlyList<bool>? _marks;

    /// <summary>그 줄을 고르지 않았을 때의 바탕.</summary>
    private Brush RestFill(int index) =>
        _marks != null && index < _marks.Count && _marks[index] ? MarkFill : Brushes.Transparent;


    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>줄 좌우 여백. 원본은 종이 테에 바짝 붙여 찍는다.</summary>
    private const double RowPad = 3;

    /// <summary>배경 판을 창 테에서 물려 놓는 만큼. 도시 명령 창과 같은 세 점이다.</summary>
    private const double PanelInset = 3;

    /// <summary>바깥 테와 그 안쪽 테 사이의 틈. 한 점 띄워야 줄이 둘로 보인다.</summary>
    private const double EdgeGap = 1;

    /// <summary>
    /// 아래 단추 둘의 폭·높이와 사이. 게임 조각 단추다.
    /// </summary>
    /// <remarks>단추도 같은 자로 재면 원본이 제목 글씨의 1.34배인데 우리는 1.63배였다.</remarks>
    private const double ButtonWidth = 106, ButtonGap = 12;

    /// <summary>
    /// 줄 왼쪽 얼굴의 크기와 글씨까지의 틈 — 스폰서 일람이 쓴다. 초상화 80x96 의 절반이다.
    /// </summary>
    /// <remarks>게임 창에는 얼굴이 없다. 누구인지 한눈에 보려고 더한 것이라 작게 둔다.</remarks>
    private const double FaceWidth = 40, FaceHeight = 48, FaceGap = 4;

    /// <summary>이 창의 얼굴 크기 — 기본은 <see cref="FaceWidth"/> x <see cref="FaceHeight"/>, 인물정보 목록은 더 크다.</summary>
    private readonly double _faceW = FaceWidth, _faceH = FaceHeight;

    /// <summary>고른 줄. 아무것도 안 골랐으면 -1.</summary>
    private int _picked = -1;

    /// <summary>
    /// 여럿 고르기 — 누를 때마다 그 줄이 켜졌다 꺼진다. 항구 「발표」 창(<c>0x0047EA80</c>)이 쓴다.
    /// </summary>
    private readonly bool _multi;

    /// <summary>여럿 고르기에서 켜진 줄.</summary>
    private readonly SortedSet<int> _chosen = [];

    /// <summary>줄마다의 판. 고른 줄만 도드라지게 칠한다.</summary>
    private readonly List<Border> _rows = [];

    private readonly GameButton _decide;

    private ListPickDialog(IReadOnlyList<string> hints, bool choosing, string caption,
                           string header = "", IReadOnlyList<uint[]?>? faces = null,
                           IReadOnlyList<string>? subtitles = null, IReadOnlyList<bool>? marks = null,
                           bool multi = false, IReadOnlyList<string>? rightTexts = null,
                           IReadOnlyList<bool>? usable = null, Func<int, ImageSource?>? preview = null,
                           double listWidth = ListWidth, double faceHeight = FaceHeight,
                           double maxHeight = ListMaxHeight, Func<int, string>? describe = null)
    {
        _describe = describe;
        _faceH = faceHeight;
        _faceW = faceHeight * Portraits.Width / Portraits.Height;
        _marks = marks;
        _preview = preview;
        _multi = multi;
        _choosing = choosing;
        _open = i => usable == null || i >= usable.Count || usable[i];
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = GameUi.Back;

        var list = new StackPanel
        {
            Width = faces == null ? listWidth : listWidth + _faceW + FaceGap,
        };

        // 머리글 — 고를 수 없는 줄 하나를 맨 위에 둔다(조선소 개조 목록이 쓴다).
        if (header.Length > 0)
            list.Children.Add(new Border
            {
                Margin = new Thickness(1),
                Padding = new Thickness(RowPad, 0, RowPad, 0),
                Child = new GameUi.GameLabel(GameFont.BlackColor, GameUi.ItemTextHeight)
                {
                    Text = header,
                    Bold = false,
                    FallbackBrush = Brushes.Black,
                    HorizontalAlignment = HorizontalAlignment.Left,
                },
            });

        for (int i = 0; i < hints.Count; i++)
        {
            int index = i;
            // 줄은 게임 비트맵 글꼴로 찍는다 — 종이 위라 검은 벌이다.
            var label = new GameUi.GameLabel(GameFont.BlackColor, GameUi.ItemTextHeight)
            {
                Text = hints[i],
                // 줄은 <b>겹쳐 찍지 않는다</b> — 오른쪽 아래로 한 점 겹친 자국이
                // 그림자처럼 보인다. 게임 목록 글씨는 민 글씨다.
                Bold = false,
                FallbackBrush = Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
            };

            // 얼굴을 받았으면 줄 왼쪽에 작게 붙인다. 못 읽은 얼굴은 빈칸으로 두어 글씨 줄을 맞춘다.
            // 이름 아래 한 줄(스폰서 일람의 취향). 얼굴과 함께 쓰면 두 줄이 얼굴 높이 안에 든다.
            // 둘째 줄 글에 줄바꿈이 있으면 줄마다 하나씩 쌓는다(인물정보 목록의 기능 · 언어).
            FrameworkElement text = label;
            if (subtitles != null && i < subtitles.Count && subtitles[i].Length > 0)
            {
                var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label } };
                foreach (string line in subtitles[i].Split('\n'))
                    lines.Children.Add(SubLine(line));
                text = lines;
            }

            FrameworkElement content = text;
            if (faces != null)
                content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children = { Face(i < faces.Count ? faces[i] : null, _faceW, _faceH), text },
                };
            if (rightTexts != null)
            {
                var rowContent = new Grid();
                rowContent.ColumnDefinitions.Add(new ColumnDefinition());
                rowContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(content, 0);
                rowContent.Children.Add(content);

                if (i < rightTexts.Count && rightTexts[i].Length > 0)
                {
                    var right = new GameUi.GameLabel(GameFont.BlackColor, GameUi.ItemTextHeight)
                    {
                        Text = rightTexts[i],
                        Bold = false,
                        FallbackBrush = Brushes.Black,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(8, 0, 0, 0),
                    };
                    Grid.SetColumn(right, 1);
                    rowContent.Children.Add(right);
                }

                content = rowContent;
            }

            var row = new Border
            {
                Background = RestFill(i),
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                // 테 <b>바깥</b>으로 한 점을 비운다 — 고른 줄의 테가 위아래 줄에 맞닿지 않게.
                Margin = new Thickness(1),
                Padding = new Thickness(RowPad, 0, RowPad, 0),
                Cursor = choosing ? Cursors.Hand : Cursors.Arrow,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Child = content,
            };
            // 막힌 줄은 흐리게 두고 눌러도 고르지 않는다 — 설득에서 한 번 내밀었다 물린 힌트다
            // (0x004AE993 이 그 줄의 사용 가능 칸을 0 으로 두고 목록을 다시 띄운다).
            bool open = usable == null || i >= usable.Count || usable[i];
            if (!open) { row.Opacity = 0.45; row.Cursor = Cursors.Arrow; }
            // 여럿 고르기는 끌어서도 한꺼번에 켜고 끈다(DragPick) — 끌지 않고 떼면 한 줄만 켜고 끈다.
            if (choosing && open && multi) (_drag ??= Dragger(list, usable)).Attach(row, index);
            else if (choosing && open) row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Select(index); };
            _rows.Add(row);
            list.Children.Add(row);
        }

        // 고르는 창이라도 아직 아무것도 안 골랐으면 결정은 흐리다 — 원본도 그렇다.
        _decide = new GameButton("결정", Decide, BandStyle.Button, ButtonWidth)
        {
            Height = GameUi.BandRows,
            Margin = new Thickness(0, 0, ButtonGap / 2, 0),
            On = false,
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 5, 0, 5),
        };
        var stop = new GameButton("중단", Cancel, BandStyle.Button, ButtonWidth)
        {
            Height = GameUi.BandRows,
            Margin = new Thickness(ButtonGap / 2, 0, 0, 0),
        };
        buttons.Children.Add(_decide);
        buttons.Children.Add(stop);

        var title = GameUi.TitleBar(caption, Cancel);
        GameUi.EnableDrag(this, title);

        var stack = new StackPanel();
        stack.Children.Add(title);
        var page = new Border
        {
            Background = GameUi.PageFill,
            BorderBrush = GameUi.ItemEdge,
            // 테는 도시 명령 창과 같은 한 점이다(GameMenu.BoxEdge) — 두 점씩 두 겹이면
            // 바깥 테와 겹쳐 두꺼워 보인다.
            BorderThickness = new Thickness(1),
            Margin = new Thickness(3, 3, 3, 0),
            Padding = new Thickness(2, 1, 2, 1),
            // <b>가로로 넓고 세로는 줄 수를 따라간다.</b> 게임 창이 그렇다 — 두 줄이면
            // 두 줄만큼만 높고, 길어지면 그때 늘어나다 스무 줄쯤에서 멎고 굴러간다.
            // 예전에는 280x300 으로 박아 두어 줄이 몇 없어도 아래가 텅 비었다.
            // 굴림대는 게임 것(MISC.CDS 파트 3 화살표)이다 — 윈도 굴림대는 모양이 원본과 너무 다르다.
            Child = GameUi.Scroller(new Border
            {
                // 얼굴을 붙이면 그만큼 넓힌다 — 이름 칸 폭은 그대로 둔다.
                Width = faces == null ? listWidth : listWidth + _faceW + FaceGap,
                Child = list,
            }, maxHeight),
        };
        if (describe != null)
        {
            // 고른 줄의 설명을 목록 오른쪽에 둔다(인물정보 목록 — 맡은 기능의 효과).
            var side = new StackPanel { Orientation = Orientation.Horizontal };
            side.Children.Add(page);
            // 고르기 전에는 칸째 접어 둔다 — 창 폭도 목록만큼이다. 줄을 고르면 펴지며 창이 그만큼 넓어진다.
            side.Children.Add(_describePane = new Border
            {
                Visibility = Visibility.Collapsed,
                Width = DescribeWidth,
                Margin = new Thickness(0, 3, 3, 0),
                Padding = new Thickness(10, 8, 10, 8),
                Background = GameUi.PageFill,
                BorderBrush = GameUi.ItemEdge,
                BorderThickness = new Thickness(1),
                Child = _describeText,
            });
            stack.Children.Add(side);

            // 설명 칸이 펴지며 창이 넓어지면 <b>가운데를 지키도록</b> 왼쪽으로 반만큼 민다 — 오른쪽으로만 늘어 치우쳤다.
            SizeChanged += (_, e) =>
            {
                if (e.WidthChanged && e.PreviousSize.Width > 0)
                    Left -= (e.NewSize.Width - e.PreviousSize.Width) / 2;
            };
        }
        else if (preview == null) stack.Children.Add(page);
        else
        {
            // 고른 줄의 그림을 목록 오른쪽에 둔다 — 「선두상 선택」(0x00443920 이 +0xAC 의 선수상을
            // 0x00465850(6, 번호)로 아이템에 옮겨 0x00406870 으로 찍는다).
            var side = new StackPanel { Orientation = Orientation.Horizontal };
            side.Children.Add(page);
            // 고르기 전에는 칸째 접어 둔다 — 빈 칸이 어색하다. 줄을 고르면 펴지며 창이 그만큼 넓어진다.
            side.Children.Add(_previewPane = new Border
            {
                Visibility = Visibility.Collapsed,
                Width = ItemArt.Width,
                Height = ItemArt.Height,
                Margin = new Thickness(6, 3, 3, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = _previewImage,
            });
            stack.Children.Add(side);

            // 펴지며 창이 넓어지면 가운데를 지키도록 왼쪽으로 반만큼 민다(설명 칸과 같다).
            SizeChanged += (_, e) =>
            {
                if (e.WidthChanged && e.PreviousSize.Width > 0)
                    Left -= (e.NewSize.Width - e.PreviousSize.Width) / 2;
            };
        }
        stack.Children.Add(buttons);

        // 창은 <b>두 겹</b>이다 — 바깥 검은 줄 하나와 그 안의 배경 판이다.
        // <code>
        //   ┌ 검은 줄 ─────────────┐  바깥 테
        //   │ ┌ 검은 줄 ─────────┐ │  배경 판(테 사이를 띄운다)
        //   │ │ 제목·목록·단추
        // </code>
        // 예전에는 가운데에 검은 줄을 한 겹 더 두었는데, 안쪽 판에도 테가 있어
        // <b>검은 줄이 둘로 겹쳐</b> 보였다.
        Content = new Border
        {
            Background = GameUi.Back,
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(1),
            Child = new Border
            {
                Background = GameUi.MenuBack,
                BorderBrush = GameUi.MenuEdge,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(EdgeGap + PanelInset),
                Child = stack,
            },
        };

        KeyDown += (_, e) => { if (e.Key is Key.Escape) Cancel(); };
        PreviewKeyDown += OnKey;
        MouseRightButtonUp += (_, _) => Cancel();
    }

    /// <summary>고르는 창인지 — 늘어놓기만 하는 창은 글쇠로 고를 줄이 없다.</summary>
    private readonly bool _choosing;

    /// <summary>그 줄을 고를 수 있는지(막힌 줄은 건너뛴다).</summary>
    private readonly Func<int, bool> _open;

    /// <summary>글쇠 커서가 선 줄. 아직 안 움직였으면 -1.</summary>
    private int _cursor = -1;

    /// <summary>
    /// 글쇠로 고른다 — 위/아래(숫자판 8/2) · Tab(Shift+Tab 은 거꾸로)으로 줄을 옮기고 Enter 로 결정한다.
    /// 한 줄 고르기는 커서가 선 줄이 곧 고른 줄이고, 여럿 고르기(발표)는 Space 로 그 줄을 켜고 끈다.
    /// 원본 차림표(<c>0x00487770</c>)처럼 막힌 줄은 건너뛰고 끝에서 감긴다.
    /// </summary>
    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (!_choosing || _rows.Count == 0) return;
        switch (GameUi.Arrow(e.Key))
        {
            case Key.Up or Key.Left:
                Step(-1);
                break;
            case Key.Down or Key.Right:
                Step(+1);
                break;
            case Key.Tab:
                Step((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : +1);
                break;
            case Key.Space when _multi:
                if (_cursor >= 0) Select(_cursor);
                else Step(+1);
                break;
            case Key.Enter or Key.Space:
                // 여럿 고르기에서 아무것도 안 켰으면 커서 줄을 켜고 결정한다.
                if (_multi && _chosen.Count == 0 && _cursor >= 0) Select(_cursor);
                if (_decideReady) Decide();
                else Step(+1);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>커서를 다음(+1) · 앞(-1) 고를 수 있는 줄로 옮긴다.</summary>
    private void Step(int way)
    {
        int start = _cursor >= 0 ? _cursor : _multi ? -1 : _picked;
        for (int k = 1; k <= _rows.Count; k++)
        {
            int at = start < 0
                ? (way > 0 ? k - 1 : _rows.Count - k)
                : ((start + way * k) % _rows.Count + _rows.Count) % _rows.Count;
            if (!_open(at)) continue;
            _cursor = at;
            if (_multi)
            {
                for (int i = 0; i < _rows.Count; i++) Paint(i, _chosen.Contains(i));
                ShowPreview(at);
            }
            else Select(at);
            _rows[at].BringIntoView();
            return;
        }
    }

    /// <summary>줄 번호로 오른쪽 설명 글을 내는 것. 없으면 설명 칸이 없다.</summary>
    private readonly Func<int, string>? _describe;

    /// <summary>오른쪽 설명 칸 폭.</summary>
    private const double DescribeWidth = 330;

    /// <summary>오른쪽 설명 글 — 게임 글꼴 줄들이다. 고른 줄이 바뀔 때마다 갈아 끼운다.</summary>
    private readonly StackPanel _describeText = new();

    /// <summary>설명 칸 한 줄에 드는 칸 수(한글 한 자가 두 칸) — 칸 폭에서 안쪽 여백을 뺀 만큼이다.</summary>
    private const int DescribeCells = (int)((DescribeWidth - 22) / 8);

    /// <summary>
    /// 설명 글을 게임 글꼴 줄로 찍는다 — 목록과 같은 글꼴이라야 한 창처럼 보인다. 줄바꿈은 그대로 두고,
    /// 넘치는 줄은 띄어쓰기 자리에서 접는다. 접힌 다음 줄은 첫 줄의 들여쓰기(● 뒤)만큼 들인다.
    /// </summary>
    private void ShowDescription(string text)
    {
        _describeText.Children.Clear();
        foreach (string paragraph in text.Split('\n'))
            foreach (string line in Fold(paragraph, DescribeCells))
                _describeText.Children.Add(new GameUi.GameLabel(GameFont.BlackColor, GameUi.ItemTextHeight)
                {
                    Text = line.Length == 0 ? " " : line,
                    Bold = false,
                    FallbackBrush = Brushes.Black,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 1, 0, 1),
                });
    }

    /// <summary>한 문단을 칸 수에 맞춰 접는다. 접힌 줄은 「● 」 · 앞 빈칸만큼 들인다.</summary>
    private static IEnumerable<string> Fold(string paragraph, int cells)
    {
        static int Width(string s) => s.Sum(c => c < 0x80 ? 1 : 2);
        if (Width(paragraph) <= cells) { yield return paragraph; yield break; }

        int lead = paragraph.Length - paragraph.TrimStart().Length;
        string indent = new(' ', paragraph.TrimStart().StartsWith('●') ? lead + 3 : lead);
        var line = new System.Text.StringBuilder();
        foreach (string word in paragraph.Split(' '))
        {
            string next = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Width(next) > cells)
            {
                yield return line.ToString();
                line.Clear().Append(indent).Append(word);
            }
            else line.Clear().Append(next);
        }
        if (line.Length > 0) yield return line.ToString();
    }

    /// <summary>오른쪽 설명 칸 판 — 줄을 고르기 전에는 접어 둔다.</summary>
    private Border? _describePane;

    /// <summary>곁 그림 칸 — 줄을 고르기 전에는 접어 둔다.</summary>
    private Border? _previewPane;

    /// <summary>곁 그림을 갈아 끼우고 칸을 편다.</summary>
    private void ShowPreview(int index)
    {
        if (_preview == null) return;
        _previewImage.Source = _preview(index);
        if (_previewPane != null) _previewPane.Visibility = Visibility.Visible;
    }

    /// <summary>줄 번호로 곁 그림을 내는 것. 없으면 곁 그림 칸이 없다.</summary>
    private readonly Func<int, ImageSource?>? _preview;

    /// <summary>곁 그림 — 고른 줄이 바뀔 때마다 갈아 끼운다.</summary>
    private readonly Image _previewImage = new()
    {
        Width = ItemArt.Width,
        Height = ItemArt.Height,
        SnapsToDevicePixels = true,
    };

    /// <summary>여럿 고르기의 끌어 고르기. 여럿 고르기가 아니면 null.</summary>
    private DragPick? _drag;

    /// <summary>줄들 위에서 끌어 켜고 끄는 손을 짓는다.</summary>
    private DragPick Dragger(UIElement list, IReadOnlyList<bool>? usable) => new(
        list, _rows,
        isOn: _chosen.Contains,
        set: (i, on) => { if (on) _chosen.Add(i); else _chosen.Remove(i); },
        changed: at =>
        {
            ShowPreview(at);
            for (int i = 0; i < _rows.Count; i++) Paint(i, _chosen.Contains(i));
            _decide.On = _decideReady = _chosen.Count > 0;
        },
        open: i => usable == null || i >= usable.Count || usable[i]);

    /// <summary>한 줄을 고른다. 고르고 나야 결정이 살아난다.</summary>
    private void Select(int index)
    {
        ShowPreview(index);
        if (_describe != null)
        {
            ShowDescription(_describe(index));
            if (_describePane != null) _describePane.Visibility = Visibility.Visible;
        }
        if (_multi)
        {
            if (!_chosen.Remove(index)) _chosen.Add(index);
            for (int i = 0; i < _rows.Count; i++) Paint(i, _chosen.Contains(i));
            _decide.On = _decideReady = _chosen.Count > 0;
            return;
        }

        _picked = _cursor = index;
        // 고른 줄은 <b>남색 바탕에 흰 글씨</b>다 — 종이 위 검은 글씨를 그대로 두면
        // 바탕에 묻힌다. 테는 바탕보다 훨씬 짙어 한 겹 파인 것처럼 보인다.
        for (int i = 0; i < _rows.Count; i++) Paint(i, i == index);

        _decide.On = true;
        _decideReady = true;
    }

    /// <summary>줄 하나를 고른 모양 또는 쉬는 모양으로 칠한다.</summary>
    private void Paint(int i, bool on)
    {
        // 고르지 않은 줄은 제 바탕으로 — 도드라진 줄이면 갈색이 남는다.
        _rows[i].Background = on ? PickFill : RestFill(i);
        // 여럿 고르기의 글쇠 커서는 테만 짙게 둘러 어느 줄에 섰는지 보인다.
        _rows[i].BorderBrush = on || (_multi && i == _cursor) ? PickEdge : Brushes.Transparent;
        // 얼굴 · 둘째 줄이 붙은 줄은 글씨가 판 안에 들어 있다 — 든 글씨를 다 뒤집는다.
        // 글씨색만 뒤집는다 — 겹쳐 찍기는 어느 줄에서도 안 한다.
        foreach (var label in LabelsIn(_rows[i].Child))
            label.TextColor = Equals(label.Tag, DimTag)
                ? on ? DimOnPick : DimInk
                : on ? GameFont.WhiteColor : GameFont.BlackColor;
    }

    private bool _decideReady;

    /// <summary>줄 안의 글씨를 다 찾는다 — 이름 한 줄이거나, 얼굴·둘째 줄과 함께 판에 들어 있다.</summary>
    private static IEnumerable<GameUi.GameLabel> LabelsIn(object? element) => element switch
    {
        GameUi.GameLabel label => [label],
        Panel panel => panel.Children.Cast<object>().SelectMany(LabelsIn),
        _ => [],
    };

    /// <summary>
    /// 이름 밑 한 줄. 낱말 앞에 <c>~</c> 를 붙이면 그 낱말만 흐린 색(<see cref="DimInk"/>)으로 찍는다 —
    /// 인물정보 목록이 그 자리에서 안 쓰이는 기능을 흐리게 낸다.
    /// </summary>
    private static FrameworkElement SubLine(string line)
    {
        GameUi.GameLabel Word(string text, byte color) => new(color, GameUi.ItemTextHeight)
        {
            Text = text,
            Bold = false,
            FallbackBrush = color == DimInk ? Brushes.Gray : Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Left,
            // 흐린 낱말은 표시를 남긴다 — 줄을 고르고 풀 때(Paint) 흐린 색을 되살린다.
            Tag = color == DimInk ? DimTag : null,
        };

        if (!line.Contains('~')) return Word(line, GameFont.BlackColor);

        var words = new StackPanel { Orientation = Orientation.Horizontal };
        string[] parts = line.Split(' ');
        for (int k = 0; k < parts.Length; k++)
        {
            string part = parts[k];
            bool dim = part.StartsWith('~');
            string text = (dim ? part[1..] : part) + (k < parts.Length - 1 ? " " : "");
            words.Children.Add(Word(text, dim ? DimInk : GameFont.BlackColor));
        }
        return words;
    }

    /// <summary>흐린 글자색 — 공용 색표 21번 <c>#80786C</c>.</summary>
    private const byte DimInk = 21;

    /// <summary>고른 줄(남색 바탕) 위의 흐린 글자색 — 공용 색표 34번 <c>#908874</c>.</summary>
    private const byte DimOnPick = 34;

    /// <summary>흐린 낱말 표시(<see cref="FrameworkElement.Tag"/>).</summary>
    private const string DimTag = "dim";

    /// <summary>줄 왼쪽의 작은 얼굴. 그림이 없으면 같은 크기의 빈칸이다.</summary>
    private static FrameworkElement Face(uint[]? bgra, double width, double height)
    {
        var margin = new Thickness(0, 1, FaceGap, 1);
        if (bgra == null || bgra.Length < Portraits.Width * Portraits.Height)
            return new Border { Width = width, Height = height, Margin = margin };

        var bitmap = Portraits.Bitmap(bgra);
        bitmap.Freeze();
        var image = new Image
        {
            Source = bitmap,
            Width = width,
            Height = height,
            Stretch = Stretch.Fill,
            Margin = margin,
        };
        RenderOptions.SetBitmapScalingMode(image, Portraits.Scaling(image.Source));
        return image;
    }

    /// <summary>결정 — 고른 것이 있어야 눌린다.</summary>
    private void Decide()
    {
        if (_decideReady) Close();
    }

    private void Cancel()
    {
        _picked = -1;
        _chosen.Clear();
        Close();
    }

    /// <summary>줄을 늘어놓기만 한다. 하나도 없으면 그렇다고 알린다.</summary>
    /// <param name="caption">창 제목. 안 주면 「취득 힌트 일람」이다.</param>
    /// <param name="whenEmpty">줄이 하나도 없을 때 알릴 말.</param>
    public static void Show(Window owner, IReadOnlyList<string> hints,
                            string caption = "취득 힌트 일람",
                            string whenEmpty = "설득 가능한 힌트가 없습니다")
    {
        if (hints.Count == 0)
        {
            NoticeDialog.Show(owner, whenEmpty);
            return;
        }
        new ListPickDialog(hints, choosing: false, caption) { Owner = owner }.ShowDialog();
    }

    /// <summary>
    /// 한 줄을 고르게 한다. 고른 줄 번호를 내고, 중단하면 -1 이다.
    /// 고를 것이 없으면 <paramref name="whenEmpty"/> 로 알리고 -1 을 낸다.
    /// </summary>
    /// <remarks>
    /// 원본도 창 하나를 「취득 힌트 일람」과 「스폰서 일람」 두 군데에 쓴다
    /// (<c>0x004769A0</c> 와 <c>0x00476660</c> 이 같은 모양이다).
    /// </remarks>
    /// <param name="header">줄 위에 얹을 머리글. 빈 글이면 안 얹는다.</param>
    /// <param name="faces">줄마다 왼쪽에 붙일 초상화(80x96 BGRA). 없으면 글씨만 늘어놓는다.</param>
    /// <param name="subtitles">줄마다 이름 아래에 붙일 한 줄. 빈 글이면 그 줄은 이름만 있다.</param>
    /// <param name="marks">줄마다 <c>#DEC6AD</c> 바탕으로 도드라지게 할지. 없으면 안 칠한다.</param>
    /// <param name="usable">줄마다 고를 수 있는지. false 인 줄은 흐리고 눌리지 않는다. 없으면 다 고를 수 있다.</param>
    /// <param name="preview">줄 번호로 목록 오른쪽에 얹을 120x120 그림을 낸다. 없으면 곁 그림 칸이 없다.</param>
    /// <param name="listWidth">목록 폭. 줄이 길어 잘리면 넓힌다.</param>
    /// <param name="preselect">처음부터 골라 둘 줄. 음수면 아무것도 안 골라 둔다(결정이 흐리다).</param>
    /// <param name="faceHeight">초상화 높이. 폭은 초상화 비(80:96)를 따른다. 기본은 작은 얼굴(48)이다.</param>
    public static int Pick(Window owner, IReadOnlyList<string> items,
                           string caption = "취득 힌트 일람",
                           string whenEmpty = "설득 가능한 힌트가 없습니다",
                           string header = "",
                           IReadOnlyList<uint[]?>? faces = null,
                           IReadOnlyList<string>? subtitles = null,
                           IReadOnlyList<bool>? marks = null,
                           IReadOnlyList<string>? rightTexts = null,
                           IReadOnlyList<bool>? usable = null,
                           Func<int, ImageSource?>? preview = null,
                           double listWidth = ListWidth,
                           int preselect = -1,
                           double faceHeight = FaceHeight,
                           double maxHeight = ListMaxHeight,
                           Func<int, string>? describe = null)
    {
        if (items.Count == 0)
        {
            NoticeDialog.Show(owner, whenEmpty);
            return -1;
        }

        var dlg = new ListPickDialog(items, choosing: true, caption, header, faces, subtitles, marks,
                                     rightTexts: rightTexts, usable: usable, preview: preview,
                                     listWidth: listWidth, faceHeight: faceHeight, maxHeight: maxHeight,
                                     describe: describe) { Owner = owner };
        if (preselect >= 0 && preselect < items.Count
            && (usable == null || preselect >= usable.Count || usable[preselect]))
        {
            dlg.Select(preselect);
            // 목록이 길면 고른 줄이 아래에 묻힌다 — 자리를 잡은 뒤에 굴려 보인다.
            dlg.Loaded += (_, _) => dlg.Dispatcher.BeginInvoke(() => dlg._rows[preselect].BringIntoView(),
                                                               System.Windows.Threading.DispatcherPriority.Loaded);
        }
        dlg.ShowDialog();
        return dlg._picked;
    }

    /// <summary>
    /// 여러 줄을 고르게 한다 — 누를 때마다 켜고 끈다. 켠 줄 번호를 차례대로 내고, 중단하면 빈 목록이다.
    /// </summary>
    /// <param name="preset">처음부터 켜 둘 줄 — 물음에 아니오로 되돌아올 때 고르던 것을 살린다.</param>
    public static IReadOnlyList<int> PickMany(Window owner, IReadOnlyList<string> items, string caption,
                                              IReadOnlyCollection<int>? preset = null)
    {
        if (items.Count == 0) return [];

        var dlg = new ListPickDialog(items, choosing: true, caption, multi: true) { Owner = owner };
        if (preset != null)
            foreach (int i in preset)
                if (i >= 0 && i < items.Count) dlg.Select(i);
        dlg.ShowDialog();
        return [.. dlg._chosen];
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 계약 진행 창(모드 「계약 진행 보기」) — 누구와 무슨 계약을 했고, 얼마 남았고, 술집에서 무엇을 들었는지.
/// </summary>
/// <remarks>
/// 처음에는 화면에 늘 떠 있는 쪽지였는데 자리를 차지하고 클릭을 가려, 단축키(기본 Q)로 여닫는 창으로 바꿨다(요청).
/// 채울 것은 <see cref="Engine.GameInfo.QuestOf"/> 가 짓는다.
/// </remarks>
public sealed class QuestHelperDialog : GameWindow
{
    /// <summary>글이 놓이는 폭 — 술집에서 들은 말이 길어 이 폭에서 줄을 바꾼다.</summary>
    private const double TextWidth = 420, NameWidth = 70;

    /// <summary>들은 이야기 칸의 가장 큰 키. 넘치면 굴린다.</summary>
    private const double CluesHeight = 320;

    /// <summary>글줄 사이(15점 글씨) — 글꼴 그대로 두면 여러 줄로 넘어간 이야기가 다닥다닥 붙어 읽기 어렵다(요청).</summary>
    private const double LineGap = 21;

    public QuestHelperDialog(Engine.Game game)
    {
        Title = "계약 진행";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = GameUi.Back;

        var body = new StackPanel { Margin = new Thickness(18, 12, 18, 6), Width = TextWidth };
        if (Engine.GameInfo.QuestOf(game) is { } quest)
        {
            foreach (var (name, value) in quest.Rows) body.Children.Add(Row(name, value));
            if (quest.Done) MarkDone((Grid)body.Children[0]);

            var head = Line("술집에서 들은 이야기", bold: true);
            head.Margin = new Thickness(0, 14, 0, 4);
            body.Children.Add(head);

            var clues = new StackPanel();
            foreach (var (tavern, text) in quest.Clues) clues.Children.Add(Row(tavern, text));
            if (quest.Clues.Count == 0) clues.Children.Add(Line("아직 없습니다"));
            body.Children.Add(new ScrollViewer
            {
                MaxHeight = CluesHeight,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
                Content = clues,
            });
        }
        else body.Children.Add(Line("맺은 계약이 없습니다"));

        var stack = new StackPanel();
        stack.Children.Add(GameUi.TitleBar("계약 진행", Close));
        stack.Children.Add(body);
        // 아래 줄 — 가운데 닫기, 오른쪽 끝에 취득 힌트 일람을 여는 책 그림(요청).
        _hints = QuestButton.HintFace(() => WorldMapWindow.Current?.HintsByKey(this));
        _hints.HorizontalAlignment = HorizontalAlignment.Right;
        stack.Children.Add(new Grid
        {
            Margin = new Thickness(14, 0, 14, 8),
            Children =
            {
                new GameButton("닫기", Close, width: 110) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                _hints,
            },
        });

        Content = new Border
        {
            Background = GameUi.Back,
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(2),
            Margin = new Thickness(4),
            Child = stack,
        };
        GameUi.EnableDrag(this, (UIElement)Content);

        KeyDown += (_, e) => { if (e.Key is Key.Escape or Key.Enter or Key.Space) { e.Handled = true; Close(); } };
        MouseRightButtonUp += (_, _) => Close();
    }

    private readonly Border _hints;

    /// <summary>
    /// 화면 밖 시험(<c>CDS_DIALOG=questhint</c>) — 책 그림을 눌렀다 뗀다. <b>누름이 창 끌기로 새면</b> 진짜 마우스에서는 뗌이
    /// 안 오므로(DragMove 가 가져간다) 떼지 않고 거짓을 낸다. 뗌만 올려 보던 예전 시험은 이것을 못 잡았다.
    /// </summary>
    internal bool PressHintsForTest()
    {
        var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent };
        var art = ((Panel)_hints.Child).Children[1];
        art.RaiseEvent(down);
        if (!down.Handled) return false;
        art.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
        return true;
    }

    /// <summary>이름 한 칸에 글 한 칸 — 글이 길면 글 칸 안에서 줄을 바꾼다.</summary>
    private static Grid Row(string name, string value)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = NameWidth });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var head = Line(name);
        head.Opacity = 0.7;
        head.Margin = new Thickness(0, 0, 12, 0);
        var text = Line(value);
        Grid.SetColumn(text, 1);
        row.Children.Add(head);
        row.Children.Add(text);
        return row;
    }

    /// <summary>첫 줄 오른쪽 끝(창의 오른쪽 위)에 발견 완료 표시를 붙인다(요청). 칸을 따로 두어 힌트 이름이 길어도 안 겹친다.</summary>
    private static void MarkDone(Grid row)
    {
        var mark = Line("발견 완료", bold: true);
        mark.Text = "✓ " + mark.Text;
        mark.Foreground = DoneText;
        mark.TextWrapping = TextWrapping.NoWrap;
        mark.Margin = new Thickness(12, 0, 0, 0);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(mark, 2);
        row.Children.Add(mark);
    }

    /// <summary>발견 완료 글씨 — 창 바탕에 어울리는 차분한 금빛.</summary>
    private static readonly Brush DoneText = new SolidColorBrush(Color.FromRgb(0xE2, 0xBC, 0x6A));

    private static TextBlock Line(string text, bool bold = false) => new()
    {
        Text = Local.Helpers.Lang.T(text),
        Foreground = GameUi.Text,
        FontSize = 15,
        LineHeight = LineGap,
        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap,
    };
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 지금 함대를 적어 두는 <b>쪽지 창</b> — 배마다 한 줄 「배 이름(선체)」.
/// </summary>
/// <remarks>
/// 예전에는 도시 그림 왼쪽 위에 글씨를 얹었는데, 그러면 그림(테두리·건물)을 가리는 데다
/// 자리를 옮길 수도 없었다. 그래서 <b>도시 창 밖</b>에 제 창으로 띄우고 <b>끌어 옮길 수</b>
/// 있게 했다.
///
/// 자리는 주인 창(도시 그림) 왼쪽 위에서 잰 <b>거리</b>로 들고 있다. 그래서
/// <list type="bullet">
///   <item>도시 창을 끌면 쪽지도 같은 사이를 두고 따라온다.</item>
///   <item>쪽지를 끌면 그 거리가 새로 적히고, 다음에 다른 도시에 들어가도 그 자리에 뜬다.</item>
/// </list>
/// 원본에는 없는 덧그림이라 창 테도 없고 작업표시줄에도 안 뜬다. 초점도 뺏지 않는다 —
/// 끌고 놓으면 곧바로 도시 창에 초점을 돌려준다.
/// </remarks>
public sealed class FleetLabelWindow : Window
{
    /// <summary>도시 창과 쪽지 사이. 처음에는 그림 오른쪽에 이만큼 띄워 붙인다.</summary>
    private const double Gap = 10;

    /// <summary>배 속도 쪽지의 처음 자리 — 지도 창 왼쪽에서, 아래 끝에서(아래 띠를 비킨다) 띄우는 거리.</summary>
    private const double SpeedInset = 16, SpeedBottom = 60;

    /// <summary>
    /// 주인 창 왼쪽 위에서 잰 쪽지 자리. 끌어 옮긴 자리는 설정에 적어 게임을 다시 켜도 그대로다
    /// (<see cref="Local.Settings.GameSettings.NotePlace"/>) — 예전에는 앱이 도는 동안만 기억해 다시 켜면 제자리로 돌아갔다.
    /// </summary>
    private static readonly Dictionary<Slot, (double Dx, double Dy)> Moved = Load();

    private static Dictionary<Slot, (double Dx, double Dy)> Load()
    {
        var moved = new Dictionary<Slot, (double Dx, double Dy)>();
        foreach (var slot in Enum.GetValues<Slot>())
            if (Local.Settings.GameSettings.NotePlace(slot.ToString()) is { } at) moved[slot] = at;
        return moved;
    }

    /// <summary>
    /// 쪽지 갈래 — 갈래마다 옮긴 자리를 따로 기억한다. 도시 창 곁이 처음 자리고(발견물 수는 오른쪽 아래),
    /// 배 속도는 지도 창 안이다.
    /// </summary>
    public enum Slot { Fleet, Hint, Found, Speed }

    private readonly TextBlock _text = new()
    {
        Foreground = Brushes.White,
        FontWeight = FontWeights.Bold,
        Effect = new DropShadowEffect
        {
            Color = Colors.Black,
            ShadowDepth = 1.5,
            BlurRadius = 3,
            Opacity = 1,
        },
    };

    private readonly Window _anchor;
    private readonly Slot _slot;

    /// <summary>이 쪽지의 갈래 — 창 이름 표(<see cref="WindowNames"/>)가 키로 쓴다.</summary>
    public Slot Kind => _slot;

    private FleetLabelWindow(Window anchor, double fontSize, Slot slot)
    {
        _anchor = anchor;
        _slot = slot;
        _text.FontSize = fontSize;

        // 제목은 달지 않는다 — 화면에 안 나오고, 갈래는 창 이름 표(WindowNames)가 Kind 로 가린다.
        Owner = GameWindow.Alive(anchor, this);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Cursor = Cursors.SizeAll;       // 끌어 옮기는 창이라고 알린다

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x00, 0x00, 0x00)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 6, 10, 6),
            Child = _text,
        };

        // 제목 줄만 끌 수 있고 나머지 클릭은 뒤로 넘긴다 — 쪽지가 커서 지도 클릭을 먹었다.
        OverlayNotes.PassClicks(this, 8 + fontSize * 1.4);

        // 눌러 끈다. 놓으면 새 자리를 적어 두고 초점을 도시 창에 돌려준다.
        MouseLeftButtonDown += (_, _) =>
        {
            DragMove();
            Remember();
            _anchor.Activate();
        };

        // 도시 창이 움직이면 같은 사이를 두고 따라간다(펼침 효과로 미끄러져 들어올 때도).
        anchor.LocationChanged += OnAnchorMoved;
        anchor.SizeChanged += OnAnchorMoved;
        // 동영상이 도는 동안에는 걷어 둔다(OverlayNotes).
        OverlayNotes.Changed += Apply;
        Closed += (_, _) =>
        {
            IsClosed = true;
            OverlayNotes.Changed -= Apply;
            anchor.LocationChanged -= OnAnchorMoved;
            anchor.SizeChanged -= OnAnchorMoved;
        };

        SizeChanged += (_, _) => Place();
    }

    /// <summary>창이 닫혔는지 — 닫힌 창에 글을 갈거나 보이게 하면 WPF 가 오류를 낸다.</summary>
    public bool IsClosed { get; private set; }

    private void OnAnchorMoved(object? sender, EventArgs e) => Place();

    /// <summary>주인 창 옆에 쪽지를 띄운다. 글이 비면 안 뜬다.</summary>
    public static FleetLabelWindow Attach(Window anchor, double fontSize, bool belowFleet = false) =>
        Attach(anchor, fontSize, belowFleet ? Slot.Hint : Slot.Fleet);

    /// <summary>그 갈래의 쪽지를 주인 창에 붙여 띄운다.</summary>
    public static FleetLabelWindow Attach(Window anchor, double fontSize, Slot slot)
    {
        var note = new FleetLabelWindow(anchor, fontSize, slot);
        note.Show();
        note.Place();
        return note;
    }

    /// <summary>적을 글을 갈아 준다. 빈 글이면 쪽지를 감춘다.</summary>
    /// <param name="detail">밑에 작은 글씨로 덧붙일 줄들(배 속도의 셈식 따위). 없으면 한 줄이다.</param>
    public void Set(string text, string? detail = null)
    {
        // 주인 창을 닫으며 딸린 창을 먼저 닫은 뒤에도 주인이 활성화되며 이리로 올 수 있다 — 닫힌 창은 못 띄운다.
        if (IsClosed) return;
        bool grown = text != _set || detail != _setDetail;
        (_set, _setDetail) = (text, detail);
        if (string.IsNullOrEmpty(detail)) _text.Text = text;
        else
        {
            _text.Inlines.Clear();
            _text.Inlines.Add(new System.Windows.Documents.Run(text));
            _text.Inlines.Add(new System.Windows.Documents.LineBreak());
            _text.Inlines.Add(new System.Windows.Documents.Run(detail) { FontSize = Math.Max(11, _text.FontSize * 0.5) });
        }
        _wanted = text.Length > 0;
        Apply();
        if (!grown || !_wanted) return;
        // 감춘 동안 글이 바뀌면 다시 띄워도 옛 크기 그대로라 글이 잘린다 — 크기를 다시 재게 한다.
        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;
    }

    /// <summary>마지막에 적은 글.</summary>
    private string? _set, _setDetail;

    /// <summary>보여야 하는지 — 글이 있고 사건으로 감추지 않았을 때다. 동영상이 도는 동안에는 이것과 상관없이 감춘다.</summary>
    private bool _wanted;

    /// <summary>지금 보일지 맞춘다.</summary>
    private void Apply()
    {
        if (IsClosed) return;
        Visibility = _wanted && !OverlayNotes.Held ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// 사건이 도는 동안 감춘다 — 도시 그림은 파란 막에 덮이는데 쪽지만 훤하면 어색하다.
    /// </summary>
    public void Shade(bool on)
    {
        if (IsClosed || _text.Text.Length == 0) return;
        _wanted = !on;
        Apply();
    }

    /// <summary>지금 자리를 주인 창에서 잰 거리로 적어 둔다.</summary>
    private void Remember()
    {
        Moved[_slot] = (Left - _anchor.Left, Top - _anchor.Top);
        Local.Settings.GameSettings.SetNotePlace(_slot.ToString(), Left - _anchor.Left, Top - _anchor.Top);
    }

    /// <summary>
    /// 적어 둔 거리대로 자리를 잡는다. 아직 옮긴 적이 없으면 <b>그림 오른쪽</b>에 붙이고,
    /// 거기가 화면 밖이면 왼쪽으로 돌려 붙인다.
    /// </summary>
    private void Place()
    {
        if (double.IsNaN(_anchor.Left) || double.IsNaN(_anchor.Top)) return;

        double width = ActualWidth > 0 ? ActualWidth : Width;
        if (double.IsNaN(width)) width = 0;

        double height = ActualHeight > 0 ? ActualHeight : 0;
        double dx, dy;
        if (Moved.TryGetValue(_slot, out var moved)) (dx, dy) = moved;
        else if (_slot == Slot.Speed)
        {
            // 지도 창 안쪽 왼쪽 아래 — 아래 띠를 비켜 얹는다. 옮기기 전에는 창 크기가 바뀌면 따라간다.
            dx = SpeedInset;
            // 「계약 (Q)」 단추가 그 밑에 서면 그만큼 올려 비킨다.
            dy = _anchor.ActualHeight - height - SpeedBottom
                 - (Local.Settings.GameSettings.ShowQuestHelper ? QuestButton.Tall + 13 : 0);
        }
        else if (_slot == Slot.Found)
        {
            // 도시 그림 오른쪽 아래 곁 — 함대 쪽지와 같은 쪽 아래 끝에 붙인다. 옮기기 전에는 글 높이가 바뀌면 따라간다.
            dx = _anchor.ActualWidth + Gap;
            double right = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
            if (_anchor.Left + dx + width > right) dx = -(width + Gap);
            dy = _anchor.ActualHeight - height;
        }
        else
        {
            dx = _anchor.ActualWidth + Gap;
            dy = 0;

            // 오른쪽이 화면 밖이면 그림 왼쪽에 붙인다.
            double right = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
            if (_anchor.Left + dx + width > right) dx = -(width + Gap);
            if (_slot == Slot.Hint) dy = _anchor.ActualHeight + Gap;
            // 여기서 자리를 굳히지 않는다 — 도시 창이 펼쳐지는 동안 처음 불리면 덜 펼쳐진 폭으로 굳어 쪽지가 그림을 덮는다.
        }

        (Left, Top) = OverlayNotes.OnScreen(_anchor.Left + dx, _anchor.Top + dy, width, height);
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Game.Local.Settings;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 모드 「계약 진행 보기」 — 지도 왼쪽 아래의 「계약 (Q)」 단추. 작은 글과 종이 그림만 바탕 없이 보여 그런 창이 있음을
/// 알리고, 누르면 그 창(<see cref="QuestHelperDialog"/>)을 연다(요청).
/// </summary>
/// <remarks>지도가 D3D 자식 창이라 <see cref="SeaQuickButton"/> 처럼 제 창으로 띄운다. 초점은 안 뺏는다.</remarks>
internal sealed class QuestButton : Window
{
    /// <summary>단추 높이 — 글 한 줄과 그 아래 그림. 폭은 글에 맞춘다.</summary>
    public const double Tall = 57;

    /// <summary>안 보이지만 마우스는 받는 바탕 — 아주 투명하면 투명 창이 클릭을 뒤로 흘린다.</summary>
    private static readonly Brush Clear = Frozen(Color.FromArgb(1, 0, 0, 0));

    private static readonly Brush Ink = Frozen(Color.FromRgb(0x3A, 0x1C, 0x14));

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>글 다섯 겹 — 어두운 넷을 한 칸씩 비켜 깔아 윤곽을 두르고 맨 위에 크림색. 바탕이 없어 밝은 땅 위에서도 읽혀야 한다.</summary>
    private readonly TextBlock[] _label = Words();

    private static TextBlock[] Words() =>
    [
        Word(Ink, -1, 0), Word(Ink, 1, 0), Word(Ink, 0, -1), Word(Ink, 0, 1), Word(GameUi.Text, 0, 0),
    ];

    private static TextBlock Word(Brush ink, double x, double y) => new()
    {
        Foreground = ink,
        FontSize = 11.5,
        FontWeight = FontWeights.Bold,
        HorizontalAlignment = HorizontalAlignment.Center,
        RenderTransform = new TranslateTransform(x, y),
    };

    private bool _wanted;
    private bool _closed;

    public QuestButton(Window owner, Action click)
    {
        Owner = GameWindow.Alive(owner, this);
        Title = "계약 단추";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.Width;
        Height = Tall;
        WindowStartupLocation = WindowStartupLocation.Manual;

        Content = Face(Art(IconBook.Scroll, 1.17), _label, click);

        OverlayNotes.Changed += Apply;
        Closed += (_, _) => { _closed = true; OverlayNotes.Changed -= Apply; };
    }

    /// <summary>작은 글 아래 그림 — 테두리도 바탕도 없으니 커서를 올리면 그림이 살짝 커진다.</summary>
    private static Border Face(Canvas art, TextBlock[] label, Action click)
    {
        var words = new Grid();
        foreach (var word in label) words.Children.Add(word);
        var face = new Border
        {
            Background = Clear,
            Padding = new Thickness(4, 0, 4, 0),
            Cursor = Cursors.Hand,
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { words, art } },
        };
        face.MouseEnter += (_, _) => art.RenderTransform = new ScaleTransform(1.12, 1.12);
        face.MouseLeave += (_, _) => art.RenderTransform = Transform.Identity;
        // 누름을 여기서 받는다 — 안 받으면 창 끌기(GameUi.EnableDrag)가 가져가 뗌이 안 온다(제보: 힌트를 눌러도 안 떴다).
        face.MouseLeftButtonDown += (_, e) => e.Handled = true;
        face.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return face;
    }

    /// <summary>계약 진행 창에 놓는 「힌트 (H)」 — 펼친 책. 누르면 취득 힌트 일람을 연다(요청).</summary>
    public static Border HintFace(Action click)
    {
        var label = Words();
        foreach (var word in label) word.Text = $"{Lang.T("힌트")} ({ShortcutDialog.Pretty(GameSettings.HintsKey)})";
        return Face(Art(IconBook.Book), label, click);
    }

    private static Canvas Art(IconBook.Icon icon, double scale = 1)
    {
        var art = IconBook.Draw(icon, scale);
        art.HorizontalAlignment = HorizontalAlignment.Center;
        art.Margin = new Thickness(0, 3, 0, 0);
        return art;
    }

    public bool IsClosed => _closed;

    /// <summary>화면 자리(WPF 단위, 단추 왼쪽 위)에 놓고 보이거나 감춘다. 글쇠는 그때그때 설정을 따른다.</summary>
    public void Set(bool show, Point at)
    {
        if (_closed) return;
        _wanted = show;
        if (show)
        {
            string text = $"{Lang.T("계약")} ({ShortcutDialog.Pretty(GameSettings.QuestKey)})";
            if (_label[0].Text != text)
                foreach (var word in _label) word.Text = text;
            Left = at.X;
            Top = at.Y;
        }
        Apply();
    }

    private void Apply()
    {
        if (_closed) return;
        bool show = _wanted && !OverlayNotes.Held;
        try
        {
            if (show && !IsVisible) Show();
            else if (!show && IsVisible) Hide();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // 투명 창을 못 띄우면 버린다 — 다음 번에 새로 짓는다(SeaQuickButton 과 같다).
            _closed = true;
            OverlayNotes.Changed -= Apply;
            GameWindow.TryClose(this);
        }
    }
}

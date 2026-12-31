using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 「함대 만들기…」의 첫 창 — 기존 함대를 바탕으로 만들지, 처음부터 구성할지 고른다. 만든 함대가 있으면 그것을 고치는 길도 낸다.
/// </summary>
internal sealed class FleetStartDialog : GameWindow
{
    /// <summary>고른 길.</summary>
    public enum Way { Cancel, Copy, Blank, Edit }

    private readonly ComboBox _base = new() { Width = 220, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
    private readonly ComboBox _mine = new() { Width = 220, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
    private readonly FleetPicture _picture = new() { Margin = new Thickness(0, 0, 0, 8) };
    private Way _way = Way.Cancel;
    private Fleet? _picked;

    private FleetStartDialog(Engine.Game game, string? start)
    {
        Title = "함대 만들기";
        Width = 580;
        SizeToContent = SizeToContent.Height;
        Background = Brushes.White;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        void Fill(ComboBox box, IEnumerable<Fleet> fleets)
        {
            foreach (var fleet in fleets) box.Items.Add(new ComboBoxItem { Content = fleet.Name, Tag = fleet });
            box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((Fleet)i.Tag).Name == start) ?? (box.Items.Count > 0 ? box.Items[0] : null);
        }
        Fill(_base, FleetTable.All);
        Fill(_mine, FleetTable.Mine);

        void Draw()
        {
            if (Of(_base) is { } fleet) _picture.Show(game, fleet.Admiral, fleet.Nation, fleet.Ships);
        }
        _base.SelectionChanged += (_, _) => Draw();
        Draw();

        var page = new StackPanel { Margin = new Thickness(12, 12, 12, 10) };
        page.Children.Add(Part("기존 함대를 바탕으로 만들기", "고른 함대의 제독과 배를 가져와서 바꾸고 싶은 것만 고칩니다.",
                               Push("이 함대로 만들기", () => Go(Way.Copy, Of(_base))), _base, _picture));
        page.Children.Add(Part("처음부터 구성하기", "카라벨 한 척에서 시작해 제독과 배를 하나씩 정합니다.",
                               Push("처음부터 만들기", () => Go(Way.Blank, null))));
        if (FleetTable.Mine.Count > 0)
            page.Children.Add(Part("만들어 둔 함대 고치기", "", Push("고치기", () => Go(Way.Edit, Of(_mine))), _mine));
        var cancel = Push("취소", Close);
        cancel.IsCancel = true;
        cancel.HorizontalAlignment = HorizontalAlignment.Right;
        page.Children.Add(cancel);
        Content = page;
    }

    private static Fleet? Of(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as Fleet;

    private void Go(Way way, Fleet? fleet)
    {
        (_way, _picked) = (way, fleet);
        Close();
    }

    private static Button Push(string text, Action act)
    {
        var button = new Button { Content = text, Padding = new Thickness(14, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) => act();
        return button;
    }

    /// <summary>길 하나 — 제목, 풀이, 고르는 것들, 단추를 테 안에 쌓는다.</summary>
    private static Border Part(string title, string note, Button go, params UIElement[] middle)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) });
        if (note.Length > 0) stack.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        foreach (var part in middle) stack.Children.Add(part);
        stack.Children.Add(go);
        return new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 10), Child = stack };
    }

    /// <summary>화면 밖 시험 — 그 글의 단추를 누른다.</summary>
    internal void PressForTest(string text) =>
        ((StackPanel)Content).Children.OfType<Border>().SelectMany(b => ((StackPanel)b.Child).Children.OfType<Button>())
            .First(b => b.Content as string == text).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>창을 띄워 만드는 길을 묻는다.</summary>
    /// <param name="start">처음 골라 둘 함대 이름.</param>
    public static (Way Way, Fleet? Fleet) Ask(Window owner, Engine.Game game, string? start)
    {
        var window = new FleetStartDialog(game, start) { Owner = owner };
        window.ShowDialog();
        return (window._way, window._picked);
    }
}

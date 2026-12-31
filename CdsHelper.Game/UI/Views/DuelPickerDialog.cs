using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CdsHelper.Game.Local.Helpers;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 커스텀 발견물 · 추가 퀘스트 장면의 「[일기토]」 줄을 짓는 창 — 상대 인물과 무대를 고르고, 상대의 얼굴 · 능력 · 싸우는 모습을 본다.
/// </summary>
public sealed class DuelPickerDialog : GameWindow
{
    private readonly Engine.Game _game;
    private readonly TextBox _find = new() { Width = 240, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ListBox _list = new() { Margin = new Thickness(10, 6, 10, 6) };
    private readonly ComboBox _stage = new() { Width = 160 };
    private readonly Image _face = new() { Width = 84, Height = 96, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top };

    /// <summary>지은 줄의 글(「[일기토]」 뒤). 안 지었으면 null.</summary>
    public string? Picked { get; private set; }

    private DuelPickerDialog(Engine.Game game, string current)
    {
        _game = game;
        Title = "일기토 넣기";
        Width = 640;
        Height = 620;
        Background = Brushes.White;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _stage.Items.Add("정하지 않음 (초원)");
        foreach (string name in DuelTerms.Stages) _stage.Items.Add(name);

        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 10, 10, 0), Children = { Label("상대 찾기"), _find } };
        var where = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 4, 10, 6), Children = { Label("무대"), _stage, Label("  싸우는 곳의 배경입니다") } };

        var seen = new DockPanel();
        DockPanel.SetDock(_face, Dock.Left);
        seen.Children.Add(_face);
        seen.Children.Add(_info);
        var preview = new Border
        {
            BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), Padding = new Thickness(8), Height = 134,
            Margin = new Thickness(10, 0, 10, 4), Child = seen,
        };

        var ok = new Button { Content = "넣기", Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
        ok.Click += (_, _) => Choose();
        var cancel = new Button { Content = "취소", Padding = new Thickness(14, 2, 14, 2), IsCancel = true };
        cancel.Click += (_, _) => Close();
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(10, 4, 10, 10), Children = { ok, cancel },
        };

        var page = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        foreach (var low in new UIElement[] { bar, preview, where }) DockPanel.SetDock(low, Dock.Bottom);
        foreach (var part in new UIElement[] { top, bar, preview, where, _list }) page.Children.Add(part);
        Content = page;

        var now = DuelTerms.Parse(current);
        _stage.SelectedIndex = now.Stage + 1;
        _find.TextChanged += (_, _) => Fill(PickedId);
        _list.SelectionChanged += (_, _) => Preview();
        _stage.SelectionChanged += (_, _) => Preview();
        _list.MouseDoubleClick += (_, _) => Choose();
        Loaded += (_, _) => { Fill(now.Person); _find.Focus(); };
    }

    private int PickedId => _list.SelectedItem is ListBoxItem { Tag: PersonTable.Row row } ? row.Id : -1;

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };

    /// <summary>찾기로 거른 인물을 늘어놓는다. 바다 괴물은 뺀다.</summary>
    private void Fill(int pick)
    {
        _list.Items.Clear();
        string want = _find.Text.Trim();
        foreach (var row in PersonTable.Open().People)
        {
            if (row.Name.Length == 0 || SeaTerms.IsMonster(row.Id)) continue;
            if (want.Length > 0 && !row.Name.Contains(want, StringComparison.OrdinalIgnoreCase) && row.Id.ToString() != want) continue;
            string job = _game.PersonTemplates?.Find(row.Id)?.JobName is { Length: > 0 } j ? $"  [{j}]" : "";
            var item = new ListBoxItem { Content = $"{row.Id,3}  {row.Name}{job}  무력 {FleetView.CaptainOf(_game, row.Id).Might - 1}", Tag = row };
            _list.Items.Add(item);
            if (row.Id == pick) _list.SelectedItem = item;
        }
        if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
        Preview();
    }

    /// <summary>적어 넣을 상대 이름 — 이름이 겹치는 인물(족장 따위)이면 번호로 적는다.</summary>
    private static string NameOf(PersonTable.Row row) => SeaTerms.PersonOf(row.Name) == row.Id ? row.Name : $"{row.Id}";

    private void Preview()
    {
        if (_list.SelectedItem is not ListBoxItem { Tag: PersonTable.Row row })
        {
            _face.Source = null;
            _info.Text = "상대를 골라 주세요.";
            return;
        }
        var who = FleetView.CaptainOf(_game, row.Id);
        _face.Source = _game.PersonFace(row.Id) is { } art ? Portraits.Bitmap(art) : null;
        // 능력은 날값(보이는 값 + 1)이라 하나 뺀다.
        int nation = _game.PersonTemplates?.Find(row.Id)?.Nation ?? -1;
        _info.Text = $"[일기토] {DuelTerms.Write(NameOf(row), _stage.SelectedIndex - 1)}\n\n"
                     + $"체력 {(row.Stats.Length > 0 ? row.Stats[0] - 1 : 0)} · 무력 {who.Might - 1} · 운 {who.Luck - 1} · 검술 {who.Sword}\n"
                     + $"국적 {(nation >= 0 ? FleetView.NationName(_game, nation) : "없음")} — {FighterSprites.SetNames[_game.DuelSetOf(row.Id)]} 모습으로 나옵니다.\n"
                     + "무기와 갑옷은 싸울 때마다 굴립니다.";
    }

    private void Choose()
    {
        if (_list.SelectedItem is not ListBoxItem { Tag: PersonTable.Row row })
        {
            MessageBox.Show(this, "상대를 골라 주세요.", Title);
            return;
        }
        Picked = DuelTerms.Write(NameOf(row), _stage.SelectedIndex - 1);
        Close();
    }

    /// <summary>창을 띄워 일기토 줄을 짓는다. 「[일기토]」 뒤의 글, 취소했으면 null.</summary>
    public static string? Pick(Window owner, Engine.Game game, string current = "")
    {
        var window = new DuelPickerDialog(game, current) { Owner = owner };
        window.ShowDialog();
        return window.Picked;
    }
}

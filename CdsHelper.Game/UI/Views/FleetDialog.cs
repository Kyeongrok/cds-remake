using System.Windows;
using System.Windows.Media;

namespace CdsHelper.Game.UI.Views;

/// <summary>함대 창 — 함대 칸(<see cref="FleetPanel"/>)을 따로 띄운다.</summary>
public sealed class FleetDialog : GameWindow
{
    private readonly FleetPanel _panel;

    private FleetDialog(Engine.Game game, string? start)
    {
        Title = "함대";
        Width = 1180;
        Height = 760;
        Background = Brushes.White;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = _panel = new FleetPanel(game, start, Close);
        Closing += (_, e) => e.Cancel = !_panel.MayLeave();
    }

    /// <summary>창을 띄운다. 이번에 마지막으로 적은 함대 이름, 없으면 null.</summary>
    /// <param name="start">처음 펼칠 함대 이름.</param>
    public static string? Show(Window owner, Engine.Game game, string? start = null)
    {
        var window = new FleetDialog(game, start) { Owner = owner };
        window.ShowDialog();
        return window._panel.Saved;
    }

    /// <summary>「함대 만들기…」 — 만드는 길(<see cref="FleetStartDialog"/>)을 먼저 묻고 함대 창을 띄운다. 마지막으로 적은 함대 이름, 없으면 null.</summary>
    /// <param name="now">지금 고른 함대 이름.</param>
    public static string? Create(Window owner, Engine.Game game, string? now = null)
    {
        var (way, fleet) = FleetStartDialog.Ask(owner, game, now);
        if (way == FleetStartDialog.Way.Cancel) return null;
        var window = new FleetDialog(game, way == FleetStartDialog.Way.Edit ? fleet?.Name : null) { Owner = owner };
        if (way == FleetStartDialog.Way.Blank) window._panel.New();
        else if (way == FleetStartDialog.Way.Copy && fleet != null) window._panel.NewFrom(fleet);
        window.ShowDialog();
        return window._panel.Saved;
    }
}

using System.Windows;
using CdsHelper.Game.Local.Helpers;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 도서관 — 들어설 때 사서가 건네는 인사와 서가 열람.
/// </summary>
/// <remarks>
/// 원본도 서가를 보여 주기 전에 한마디를 낸다. 대답은 받지 않는다 — 화면에도 단추가
/// "확인" 하나뿐이라 물음이 아니라 인사다.
/// </remarks>
/// <param name="view">이 도서관을 낸 도시 창. 창들의 주인이다.</param>
/// <param name="game">이 판 — 책 표와 화자 얼굴이 여기서 온다.</param>
/// <param name="cityId">이 마을 번호.</param>
/// <param name="cityName">이 마을 이름. 서가 제목에 붙는다.</param>
/// <param name="culture">이 마을 문화권. 사서 얼굴이 여기 따라 갈린다.</param>
/// <param name="buildings">건물 표. 책이 가리키는 건물 이름을 푼다.</param>
internal sealed class LibraryMenu(Window view, Engine.Game game, int cityId, string cityName,
                                  int culture, CityBuildingTable buildings)
{
    /// <summary>도서관의 건물 코드. 화자표에서 사서를 찾을 때 쓴다.</summary>
    private const int BuildingCode = 8;

    private readonly Window _view = view;
    private readonly Engine.Game _game = game;
    private readonly int _cityId = cityId;
    private readonly string _cityName = cityName;
    private readonly int _culture = culture;
    private readonly CityBuildingTable _buildings = buildings;

    /// <summary>사서가 건네는 한마디. 얼굴은 이 마을 문화권이 정한다.</summary>
    public void Greet() =>
        ConfirmDialog.Tell(_view, "책을 찾고 계십니까?",
                           face: _game.SpeakerFace(BuildingCode, _culture));

    /// <summary>책 표를 못 읽었으면 열람 줄이 흐리다.</summary>
    public bool CanRead => _game.Books != null;

    /// <summary>
    /// 「검색」(<c>0x004B3540</c>) — 차림표에 안 뜨는 줄이라 부르는 곳이 없다. 물음만 남겨 둔다.
    /// </summary>
    /// <remarks>
    /// 일 자체는 살아 있다. 원본은 책 257권을 훑어 <b>읽은 표시(<c>+0x40</c>)가 선 것</b>을 도시와
    /// 상관없이 제목 목록 창(<c>0x004B2F60</c>)에 늘어놓고, 고른 책이 이 도서관에 없으면
    /// 「안됐습니다만, 그 책은 여기에는 없습니다.」(<c>0x00544B18</c>), 있으면 「오래 기다리셨습니다.
    /// 이 책입니다.」(<c>0x00544AF0</c>) 뒤 곧바로 편다. 읽은 표시는 책을 펴는 <c>0x00471EA0</c> 이
    /// 언어 조건(<c>0x00463E30</c>)을 채웠을 때 <c>0x00471F63</c>~<c>0x00471F6B</c> 에서 세운다.
    ///
    /// 그런데 도서관 차림표를 짓는 <c>0x004B3630</c> 이 검색 줄의 <b>보임 칸</b>(<c>[0x005800B4]</c>,
    /// 줄 0 의 <c>+4</c>)을 늘 0 으로 둔다 — 원본 화면에 검색 줄이 아예 안 뜬다. 그래서 우리도
    /// 줄을 걷었다(<see cref="Engine.Models.Facility"/>). 예전 주석은 「+0x40 을 세우는 코드가 없다」고
    /// 적었는데 틀렸다 — 결과(안 뜨는 줄)만 맞았다.
    /// </remarks>
    public void Search(Window owner) =>
        ConfirmDialog.Tell(owner, "무슨 책을 찾고 계십니까?",
                           face: _game.SpeakerFace(BuildingCode, _culture));

    /// <summary>
    /// 서가를 펼친다.
    /// </summary>
    /// <param name="owner">
    /// 서가 창의 주인. <b>명령 창을 넘겨야 한다</b> — 도시 그림 창을 주인으로 삼으면
    /// 서가를 닫을 때 활성 창이 도시 그림으로 갔다가, 명령 창을 누를 때 도로 넘어와서
    /// 창이 한 번 깜빡인다. 보급·소지품 창도 같은 까닭으로 명령 창을 주인으로 쓴다.
    /// </param>
    /// <param name="say">못 읽는 책의 까닭을 낼 곳 — 게임 화면 맨 아래 띠다.</param>
    public void Read(Window owner, Action<string>? say = null)
    {
        if (_game.Books is not { } books) return;

        LibraryDialog.Show(owner, _game.Directory, _cityName, _cityId,
                           _game.Player, books, _buildings, _game.HintName,
                           _game.Book, id => _game.Hints?.Find(id)?.Text ?? "", say,
                           _game.Sfx, Reported,
                           id => _game.Discoveries?.Table.Find(id)?.Name ?? $"발견물 {id}",
                           id => _game.Discoveries?.Named(_game.Player, id, _game.Player.Date) ?? _game.Player.HasFound(id));
    }

    /// <summary>지금 읽으면 새 힌트를 얻는 책(서가의 파란 책)들 — 도시 그림의 표시가 본다.</summary>
    public IReadOnlyList<string> Unread() =>
        _game.Books is { } books
            ? [.. new Engine.Town.LibraryReader(_game.Player, books, _buildings, Reported,
                    id => _game.Discoveries?.Named(_game.Player, id, _game.Player.Date) ?? _game.Player.HasFound(id))
                  .Unread(_cityId).Select(b => b.Title)]
            : [];

    /// <summary>
    /// 그 힌트가 가리키는 발견물을 <b>누구든 보고까지</b> 했는지 — 펼친 책의 종이 색과 책등 색이
    /// 이것으로 갈린다(힌트 상태 <c>(+4 &amp; 3) == 3</c>, <c>0x00464C50</c> · <c>0x004716A0</c>).
    /// </summary>
    /// <remarks>
    /// 그 비트는 발표자가 누구든 <c>0x004AACA0</c> 이 켠다 — 역사 항해자 · 누적 캐릭터가 먼저 보고한 것도 든다
    /// (<see cref="Engine.Discovery.DiscoveryLog.IsHintDone"/>). 예전에는 주인공이 찾아 보고한 것만 쳤다.
    /// 책으로만 얻은 힌트는 흰 종이다.
    /// </remarks>
    private bool Reported(int hint) =>
        _game.Discoveries?.IsHintDone(_game.Player, hint) == true;
}

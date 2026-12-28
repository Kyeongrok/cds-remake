using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.Engine.Town;

/// <summary>
/// 도서관 책을 <b>지금 읽을 수 있는지</b> 가르는 규칙 — 서가(<see cref="UI.Views.LibraryDialog"/>)의 책등 색과
/// 도시 그림의 「읽을 책」 표시가 같이 본다.
/// </summary>
/// <param name="reported">힌트가 가리키는 발견물을 누구든 보고했는지.</param>
/// <param name="known">그 발견물을 누구든 찾았는지. 없으면 주인공이 찾은 것만 본다.</param>
internal sealed class LibraryReader(Player player, BookTable books, CityBuildingTable names,
                                    Func<int, bool>? reported, Func<int, bool>? known)
{
    private readonly Player _player = player;
    private readonly BookTable _books = books;
    private readonly CityBuildingTable _names = names;
    private readonly Func<int, bool>? _reported = reported;

    /// <summary>파란 책(책등 색 1) — 읽으면 새 힌트를 얻는 책이다.</summary>
    public const int Blue = 1;

    /// <summary>그 도시 도서관에 올해 꽂힌 책 가운데 파란 책들.</summary>
    public IEnumerable<BookTable.Book> Unread(int cityId) =>
        _books.InLibrary(cityId, _player.Date.Year).Where(b => SpineColor(b) == Blue);

    /// <summary>「찾았다」는 발견물 칸에 이름이 있는지다 — 역사 항해자가 찾은 것도 친다.</summary>
    public bool IsKnown(int id) => known?.Invoke(id) ?? _player.HasFound(id);

    public string LanguageOf(BookTable.Book book) =>
        book.Language >= 0 && book.Language < _names.LanguageNames.Count
            ? _names.LanguageNames[book.Language]
            : $"언어 {book.Language}";

    /// <summary>
    /// 책등 색을 고른다 — 게임 <c>0x4716A0</c> 의 규칙을 그대로 옮겼다.
    /// 이미 얻은 힌트는 세지 않으므로, 한 번도 안 편 책이 곧장 초록일 수 있다.
    /// </summary>
    /// <remarks>
    /// 원본은 힌트 상태 <c>[힌트+4] &amp; 3</c> 이 0 이 아닌 것을 건너뛴다(<c>0x00471711</c>) — bit0 · bit1 은
    /// 힌트를 얻었을 때와 <b>그 발견물을 누가 보고했을 때</b>(<c>0x004AACA0</c> 의 <c>or [힌트+4], 3</c>) 켜진다.
    /// 예전에는 얻은 것만 건너뛰어, 역사 항해자가 신대륙 같은 것을 먼저 보고한 뒤에도 그 힌트가 남은 것으로 쳐져
    /// 기능이 모자라면 빨간 책으로 서 있었다(버그 리포트 #27). 원본은 그 힌트를 안 세어 초록이 된다.
    /// </remarks>
    public int SpineColor(BookTable.Book book)
    {
        bool left = false;      // 아직 못 얻은 힌트가 남았나
        foreach (int hint in book.Hints)
        {
            if (_player.HasHint(hint) || _reported?.Invoke(hint) == true) continue;
            left = true;
            if (CanRead(book) && Unlocked(hint) && KnowsSkill(hint)) return 1;   // 파랑
        }
        return left ? 2 : 0;                                    // 빨강 / 초록
    }

    /// <summary>책을 읽으려면 그 언어가 있어야 하는 자리 — 원본도 <c>3</c> 이다.</summary>
    /// <remarks><c>0x00463E41</c> 의 <c>cmp eax,3 / jl</c> 이다.</remarks>
    public const int ReadLevel = 3;

    /// <summary>
    /// 책을 읽을 수 있는지 — <b>그 언어를 3 자리까지</b> 배워야 한다(<c>0x00463DB0</c>).
    /// </summary>
    /// <remarks>
    /// 언어는 기술과 <b>딴 칸</b>에 적힌다(<see cref="Player.TongueOf"/>). 예전에는 여기서
    /// <c>LevelOf</c>(기술 칸)를 봐서 <b>언어 자리가 늘 0 으로 읽혔고</b>, 그래서 파란 책이
    /// 한 권도 안 나오고 아무 책도 못 읽었다.
    ///
    /// 원본은 <b>함대에 탄 사람 전부</b>를 훑어 그 언어를 가장 잘 아는 이를 찾는다
    /// (<c>0x0047CD20</c>) — 부하가 대신 읽어 준다. 그래서 로드리고·데·에스코베토 같은
    /// 말 잘하는 부하를 들이면 읽을 수 있는 책이 확 는다. 부하의 언어는 인물 표에서 이름으로 찾는다.
    /// </remarks>
    public bool CanRead(BookTable.Book book)
    {
        int best = _player.TongueOf(LanguageOf(book));
        if (book.Language >= 0)
            foreach (var mate in MateRows())
                if (book.Language < mate.Languages.Length)
                    best = Math.Max(best, mate.Languages[book.Language]);
        return best >= ReadLevel;
    }

    private List<PersonTable.Row>? _mateRows;

    /// <summary>함대에 탄 부하들의 인물 표 줄. 한 번만 찾는다.</summary>
    private List<PersonTable.Row> MateRows()
    {
        if (_mateRows != null) return _mateRows;
        // 인물 번호로 찾는다 — 더한 인물(황형 따위)도 든다. 원본 표에서 이름으로만 찾아 그 부하의 언어를 못 읽어 책이 다 가려졌다(제보).
        _mateRows = PersonTable.Shared.MateRows(_player);
        return _mateRows;
    }

    /// <summary>
    /// 힌트가 <b>열려 있는지</b> — 기능·언어를 보기 전의 관문이다(<c>0x0042CC90</c>).
    /// </summary>
    /// <remarks>
    /// 여기서 물리면 펼친 책에 삽화도 안 얹히고 띠에 「무슨 말인지 잘 모르겠습니다」 가 뜬다.
    /// <code>
    ///   0042CC93  [힌트+0x04] &amp; 0x08   개방 비트 — 게임이 켜 준다
    ///   0042CCA4  힌트 번호 != 184
    ///   0042CCC0  선행 발견물 여덟 칸이 다 발견되었나
    /// </code>
    /// 톨레도 도서관의 <b>카파도키아</b>(힌트 52)가 그렇다 — 신학 3 만으로는 안 되고
    /// <b>산티아고 대성당</b>(발견물 50)을 먼저 봐야 한다. 성지순례를 다녀와야 읽힌다는
    /// 것이 이것이다. 「성스러운 유물상자」(힌트 101)도 성 마르틴 교회(62)가 앞선다.
    ///
    /// <b>개방 비트는 옮길 것이 없다</b> — 힌트 표 <c>+0x2C</c> 가 120줄 모두 1 이라 판을 열 때
    /// <c>0x0042CB57</c> 가 전부 세워 두고(<c>0x0042CB60</c>), 지우는 곳은 그 초기화뿐이다.
    /// 대본 명령 <c>26 0E</c>(<c>0x0040A0F8</c>)와 세터 <c>0x004AE020</c> 은 이미 선 비트를 다시 세울 뿐이라
    /// 눈에 보이는 차이가 없다. 그래서 늘 열린 것으로 둔다.
    /// </remarks>
    public bool Unlocked(int hint)
    {
        if (hint == SealedHint) return false;

        // 먼저 찾아 두어야 할 것이 남아 있으면 아무리 배워도 안 들어온다. 「찾았다」는 발견물 칸 0 · 1 에
        // 이름이 있는지다(0x0042CCE3 → 0x004AAD80) — 역사 항해자가 찾은 것도 친다. 예전에는 주인공이 찾은
        // 것만 쳐서, 디아스가 먼저 희망봉을 찾으면 「인도 항로」가 영영 안 읽혔다.
        if (_books.NeedFor(hint).Parents is { } parents)
            foreach (int id in parents)
                if (!IsKnown(id)) return false;
        return true;
    }

    /// <summary>늘 닫혀 있는 힌트 번호(<c>0x0042CCA4</c> 의 <c>cmp 184</c>).</summary>
    public const int SealedHint = 184;

    /// <summary>
    /// 힌트의 <b>필요 기능</b>을 채웠는지(<c>0x00463E50</c>) — 없으면 된 것으로 친다.
    /// </summary>
    /// <remarks>필요 기능은 힌트 줄 <c>+0x20</c>, 그 자리는 <c>+0x28</c> 이다(<c>0x00463E72</c>). 수준은 제독과 부하 넷 가운데 가장 높은 값이다.</remarks>
    public bool KnowsSkill(int hint)
    {
        var need = _books.NeedFor(hint);
        if (need.Skill < 0 || need.Skill >= _names.SkillNames.Count) return true;

        // 제독과 부하 네 자리 가운데 <b>가장 잘 아는 사람</b>의 수준이다 — 0x00463E00 이 0x0047CCA0(기능, 0, 1, 2, 3) 으로
        // 다섯을 다 본다(언어 0x0047CD20 과 같은 셈). 예전에는 제독 것만 봐서 역사학 3 부하를 태워도 책이 안 읽혔다.
        int best = _player.LevelOf(_names.SkillNames[need.Skill]);
        foreach (var mate in MateRows())
            if (need.Skill < mate.Skills.Length)
                best = Math.Max(best, mate.Skills[need.Skill]);
        return best >= need.Level;
    }
}

using System.Diagnostics;
using CdsHelper.Game.Engine.Discovery;
using CdsHelper.Game.Engine.Market;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Helpers;
using CdsHelper.Support.Local.Models;
using CdsHelper.Support.Local.Settings;
using Prism.Ioc;

namespace CdsHelper.Game.Engine;

/// <summary>
/// 한 판. 게임 폴더와 거기서 읽어 온 표들, 제독, 주사위, 소리를 한자리에 든다.
/// </summary>
/// <remarks>
/// 화면(<see cref="UI.Views.WorldMapWindow"/> · <see cref="UI.Views.CityPicView"/>)들은 이것을
/// 받아 쓴다. 예전에는 화면마다 제 표를 열어, 이를테면 힌트 표가 네 군데서 따로 열렸다.
///
/// 표는 <b>처음 쓸 때</b> 연다 — 도시 그림만 20MB 라 미리 읽으면 첫 화면이 늦다.
/// 한 번 못 열면 다시 찾지 않는다(파일이 없는 폴더에서 틱마다 뒤지지 않게).
/// </remarks>
public sealed class Game
{
    /// <summary>게임 폴더. 아직 모르면 빈 문자열이다.</summary>
    public string Directory { get; private set; } = "";

    /// <summary>주인공 — 소지금과 가진 배. 조선소에서 배를 사면 여기서 돈이 빠진다.</summary>
    public Player Player { get; private set; } = new();

    /// <summary>판을 짓는다 — 신도시의 발견물 조건이 이 판의 발견을 보게 건다.</summary>
    public Game()
    {
        // 더한 도시(나소 따위)의 지도 좌표부터 올린다 — 도시 표를 열기 전에 좌표를 쓰는 자리가 있다.
        Local.Helpers.AddedCities.Install();
        CityFounding.Discovered = FoundBy;
        CityFounding.AllCities = () => Local.Settings.GameSettings.AllCities;
        // 모드 「해적 국가 나소」 — 끄면 나소가 지도에 없다.
        CityFounding.AddedOn = city => city != Town.Piracy.Haven || Local.Settings.GameSettings.PirateHaven;
        // 고르는 둘 밖의 나라(시나리오의 주인공)는 나라 표에서 이름을 찾는다.
        Player.NationNameOf = id => Nations?.Find(id)?.Name;
        // 부하 나이 — 표의 나이는 표를 구운 해의 것이라 해로 셈한다. 해를 모르는 표는 적어 둔 나이를 쓴다.
        // 인물 번호로 찾는다 — 번호를 모르는 옛 자료만 이름으로.
        Player.MateAgeOf = (who, year) =>
            World is { Table.Year: > 0 } world
            && (who.Person >= 0 ? world.People.FirstOrDefault(r => r.Id == who.Person)
                                : world.People.FirstOrDefault(r => r.Name == who.Name)) is { } row
                ? world.Table.AgeOn(row, year) : null;
    }

    /// <summary>모드 「중량 없음」을 주인공 쪽 무게 셈에 건다 — 설정은 이쪽에만 있다.</summary>
    static Game()
    {
        Player.IgnoresWeight = () => Local.Settings.GameSettings.NoWeight;
        Player.RichCap = () => Local.Settings.GameSettings.RichCap;
        // 모드 「작위」 대공은 어느 도시에서나 언어 1 로 대화한다(요청).
        Player.TongueFloor = p => Town.Nobility.Enabled && p.NobleRank >= Town.Nobility.MaxRank ? Town.Nobility.GrandTongue : 0;
        // 작위 패시브 — 소지품 칸이 늘고, 능력치가 늘 그만큼 높다.
        Player.ExtraItems = p => Town.Nobility.Sum(p, Town.PassiveEffect.ItemSlots);
        Player.AbilityBonus = (p, which) => Town.Nobility.Sum(p, Town.PassiveEffect.Ability, which);
    }

    /// <summary>
    /// 지금 들어와 있는 왕궁의 국왕 얼굴 — 대본의 화자 「국왕」이 쓴다. 도시 창이 건물에 들 때 걸어 둔다.
    /// </summary>
    public Func<uint[]?>? RulerFace { get; set; }

    /// <summary>
    /// 주인공을 새로 앉힌다 — <b>NEW GAME</b> 이 부른다.
    /// </summary>
    /// <remarks>
    /// 한 판을 하고 첫 화면으로 돌아온 뒤 다시 시작하면 <b>앞 판이 그대로 묻어 온다</b> —
    /// 소지금·날짜·배·소지품·발견물이 다 남는다. 판 하나를 통째로 갈아 끼우는 것이
    /// 칸을 하나씩 되돌리는 것보다 확실하다.
    ///
    /// 창들은 <c>_game.Player</c> 를 그때그때 물어보므로 갈아 끼워도 따라온다.
    /// </remarks>
    /// <returns>앉아 있던 주인공. 물러나면 <see cref="UsePlayer"/> 로 도로 앉힌다.</returns>
    public Player NewPlayer()
    {
        var before = Player;
        Player = new Player();
        return before;
    }

    /// <summary>주인공을 도로 앉힌다 — 새 게임을 짓다 말고 물러났을 때다.</summary>
    public void UsePlayer(Player player) => Player = player;

    /// <summary>
    /// 그 발견물이 그 날짜까지 찾아졌는지 — 주인공(찾은 날)이든 역사 항해자(대본 날짜)든.
    /// 신도시 조건(<see cref="CityFounding.Discovered"/>)이 쓴다.
    /// </summary>
    private bool FoundBy(int id, DateTime when) =>
        (Player.FoundDateOf(id) is { } on ? on <= when : Player.HasFound(id))
        || (Voyagers?.TakenBy(id, when) ?? -1) >= 0 || Player.ScoopedBefore(id, when);   // 누적 캐릭터가 발표한 것도(버그 리포트 #60)

    /// <summary>바다 사건 주사위.</summary>
    public Random Random { get; } = new();

    /// <summary>배경음악. 폴더를 잡을 때 그 폴더를 함께 일러 준다.</summary>
    public BgmPlayer Bgm { get; } = new();

    /// <summary>
    /// 게임 폴더를 잡는다. 폴더가 갈리면 열어 둔 표를 잊는다 — 다음에 쓸 때 새 폴더에서 연다.
    /// </summary>
    public void SetDirectory(string directory)
    {
        if (Directory == directory) return;

        Directory = directory;
        ForgetTables();
        Bgm.SetGameDirectory(directory);
    }

    /// <summary>
    /// 열어 둔 표를 다 잊는다 — 다음에 쓸 때 새로 연다. 게임 폴더가 갈리거나 타이틀에서 커스텀 팩을 바꿨을 때
    /// (<see cref="Local.Helpers.CustomPacks.Use"/>) 부른다.
    /// </summary>
    public void ForgetTables()
    {
        _cities = null;
        _roster = null;
        _cityPics = null; _cityPicsTried = false;
        _buildings = null; _buildingsTried = false;
        _books = null; _booksTried = false;
        _hints = null; _hintsTried = false;
        _sponsors = null; _sponsorsTried = false;
        _items = null; _itemsTried = false;
        _sails = null; _sailsTried = false;
        _speakers = null; _speakersTried = false;
        _nations = null; _nationsTried = false;
        _goods = null; _goodsTried = false;
        _trade = null; _tradeTried = false;
        _cityRows = null; _cityRowsTried = false;
        _faces = null; _facesTried = false;
        _effects = null; _effectsTried = false;
        _eventAnims = null; _eventAnimsTried = false;
        _guests = null; _guestsTried = false;
        _templates = null; _templatesTried = false;
        _cells = null; _cellsTried = false;
        _photos = null; _photosTried = false;
        _itemText = null; _itemTextTried = false;
        _discoveryText = null; _discoveryTextTried = false;
        _itemArt = null;
        _discoveries = null; _discoveriesTried = false;
        _voyagers = null; _voyagersTried = false;
        _townFolk = null; _townFolkTried = false;
        _history = null; _historyTried = false;
        _fighters = null; _fightersTried = false;
        _book = null; _bookTried = false;
        _barmaids = null; _barmaidsTried = false;
    }

    /// <summary>효과음. 한 벌만 두고 나눠 쓴다(<see cref="SoundBank.Shared"/> 가 들고 있다).</summary>
    public SoundBank? Sfx => Directory.Length == 0 ? null : SoundBank.Shared(Directory);

    /// <summary>도시 표. 이름·문화권이 여기서 온다 — 게임 폴더가 아니라 우리 DB 것이다.</summary>
    public CityTable CityTable => _cities ??= Local.Helpers.CityTable.Open();

    /// <summary>도시 그림(CITYCG.CDS). 20MB 라 입항을 처음 할 때에야 연다.</summary>
    public CityPictures? CityPics =>
        Once(ref _cityPics, ref _cityPicsTried, CityPictures.Open,
             () => CityPictures.LastError, "도시 그림");

    /// <summary>건물 표(CDS_95.EXE). 건물 자리·이름·가르치는 기능이 여기서 온다.</summary>
    public CityBuildingTable? Buildings =>
        Once(ref _buildings, ref _buildingsTried, CityBuildingTable.Open,
             () => CityBuildingTable.LastError, "건물 표");

    /// <summary>책 표(CDS_95.EXE). 도서관 서가를 채운다.</summary>
    public BookTable? Books =>
        Once(ref _books, ref _booksTried, BookTable.Open, () => BookTable.LastError, "책 표");

    /// <summary>힌트 표(CDS_95.EXE). 이름·등급·자금·기한이 여기서 온다.</summary>
    public HintTable? Hints =>
        Once(ref _hints, ref _hintsTried, HintTable.Open, () => HintTable.LastError, "힌트 표");

    /// <summary>후원자 표(CDS_95.EXE). 어느 자리에 누가 앉았는지와 얼굴 번호가 여기서 온다.</summary>
    /// <remarks>
    /// 개발도구(딴 프로세스)가 후원자 수치를 고쳐 적었으면 다시 짓는다(<see cref="Local.Helpers.SponsorEdits.ReloadIfChanged"/>) —
    /// 게임을 껐다 켜지 않아도 다음에 후원자 정보를 열 때 새 값이 보인다.
    /// </remarks>
    public SponsorTable? Sponsors
    {
        get
        {
            if (Local.Helpers.SponsorEdits.ReloadIfChanged()) { _sponsors = null; _sponsorsTried = false; }
            return Once(ref _sponsors, ref _sponsorsTried, SponsorTable.Open,
                        () => SponsorTable.LastError, "후원자 표");
        }
    }

    /// <summary>아이템 표(CDS_95.EXE). 발견물이 주는 물건 이름을 여기서 얻는다.</summary>
    public ItemTable? Items =>
        Once(ref _items, ref _itemsTried, ItemTable.Open, () => ItemTable.LastError, "아이템 표");

    /// <summary>나라 표(CDS_95.EXE). 도시 정보 창의 나라 칸에 쓴다.</summary>
    public NationTable? Nations =>
        Once(ref _nations, ref _nationsTried, NationTable.Open,
             () => NationTable.LastError, "나라 표");

    /// <summary>
    /// <b>제독 나라 수도의 문화권</b> — 육상전에서 아군 쪽 낯을 가릴 때 쓴다(<c>0x00447070(0)</c>).
    /// </summary>
    /// <remarks>
    /// 원본은 아군 대장 묶음(<c>+0x98</c>)의 인물 → 나라 → 수도 → <c>+0x58</c> 로 거슬러
    /// 문화권을 얻는다. 못 찾으면 서유럽(0)으로 둔다.
    /// </remarks>
    public int MyCulture =>
        CityRows?.CultureOf(Nations?.Find(Player.Nation)?.Capital ?? -1) ?? 0;

    /// <summary>교역품 표(CDS_95.EXE). 도시 특산품을 낼 때 쓴다.</summary>
    public GoodsTable? Goods =>
        Once(ref _goods, ref _goodsTried, GoodsTable.Open, () => GoodsTable.LastError, "교역품 표");

    /// <summary>
    /// 도시 시세. 시장·여관·상단 띠가 <b>한 벌</b>을 나눠 쓴다.
    /// </summary>
    /// <remarks>
    /// 값 자체는 주인공이 들고(세이브에 함께 적힌다), 이것은 그 값을 읽고 쓰는 창구다 —
    /// 새 판으로 주인공을 갈아 끼워도 창구는 그대로 따라간다.
    /// </remarks>
    public MarketRates Rates => _rates ??= new MarketRates(this);

    private MarketRates? _rates;

    /// <summary>역사 대본(<c>HIST_EV.CDS</c> · <c>HISTCHR.CDS</c>) — 도시 상태를 바꾼다.</summary>
    public CityHistory? History =>
        Once(ref _history, ref _historyTried, CityHistory.Open, () => "HIST_EV.CDS 를 못 읽었습니다", "역사 대본");

    private CityHistory? _history;
    private bool _historyTried;

    /// <summary>
    /// 개발 창 「역사이벤트」 탭 — 등록된 역사 대본 칸을 풀어 쓰고, 지금 날짜로 조건을 따져 본다. 대본을 못 읽었으면 빈 목록.
    /// </summary>
    public List<CityHistory.Entry> HistoryCatalog()
    {
        if (History is not { } history) return [];
        var player = Player;
        var voyagers = Voyagers;
        bool Found(int id, DateTime when) => player.HasFound(id) || (voyagers?.TakenBy(id, when) ?? -1) >= 0 || player.ScoopedBefore(id, when);
        var finds = Discoveries?.Table?.Discoveries.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Name) ?? [];
        var names = new CityHistory.Namer(
            city => CityName(city) is { Length: > 0 } c ? c : $"도시 {city}",
            nation => Nations?.Find(nation)?.Name is { Length: > 0 } n ? n : $"나라 {nation}",
            id => finds.TryGetValue(id, out var d) && d.Length > 0 ? d : $"{id}");
        return history.Catalog(player, player.Date.Year, player.Date.Month, CityRows, Found, names);
    }

    /// <summary>밀린 달을 세는 중인지 — 세는 동안 시세를 물어도 다시 들어오지 않게.</summary>
    private bool _catchingUp;

    /// <summary>한꺼번에 흔들 시세 달 수. 오래 건너뛰어도 목표 가까이 모이고 나면 더 셀 까닭이 없다.</summary>
    private const int MaxDriftMonths = 36;

    /// <summary>
    /// 함대가 옮긴 전염병이 가라앉기까지 달 수(원본에 없는 규칙) — 원본은 영영 안 풀린다(<c>0x00477124</c>).
    /// </summary>
    public const int PlagueMonths = 6;

    /// <summary>
    /// 달이 바뀐 만큼 원본의 달 셈(<c>0x0044B2A0</c>)을 따라잡는다 — 시세 흔들림, 그 다음 역사 대본.
    /// </summary>
    /// <remarks>
    /// 날짜는 항해·숙박·수련 따위 여러 곳에서 넘어가므로, 달마다 부르는 대신 <b>값을 물을 때</b> 밀린 달을 센다.
    /// 시세를 한 번도 안 센 판(새 판·옛 세이브)은 지금 달부터 세고, 역사 대본을 안 돌린 판은
    /// 1480년 1월부터 되짚는다 — 날짜로 정해지는 것이라 옛 세이브도 그 해의 도시 상태로 열린다.
    /// </remarks>
    public void CatchUpMonths()
    {
        var player = Player;
        if (_catchingUp || player.Date.Year < CityHistory.FirstYear) return;

        int now = CityHistory.MonthKey(player.Date.Year, player.Date.Month);
        if (player.RatesMonth == 0 || player.RatesMonth > now) player.SetRatesMonth(now);
        if (player.HistoryMonth == 0 || player.HistoryMonth > now) player.SetHistoryMonth(CityHistory.StartKey);
        // 역사 항해자의 발표(3F)는 날짜로 정해진다 — 이 주인공으로 처음 세거나 달 셈이 밖에서 바뀌었으면
        // (불러오기) 이미 지난 달의 발표를 <b>조용히</b> 되짚는다.
        bool fresh = !ReferenceEquals(_reportsFor, player) || player.HistoryMonth != _reportsKey;
        if (!fresh && player.RatesMonth == now && player.HistoryMonth == now) return;

        _catchingUp = true;
        try
        {
            if (fresh)
            {
                int done = player.HistoryMonth;
                RunVoyagerReports(player, DateTime.MinValue,
                                  new DateTime((done - 1) / 12, (done - 1) % 12 + 1, 1), tell: false);
                RunVoyagerGoods(player, DateTime.MinValue,
                                new DateTime((done - 1) / 12, (done - 1) % 12 + 1, 1), tell: false);
                _reportsFor = player;
            }
            _reportsKey = now;

            var voyagers = Voyagers;
            bool Found(int id, DateTime when) =>
                player.HasFound(id) || (voyagers?.TakenBy(id, when) ?? -1) >= 0 || player.ScoopedBefore(id, when);

            int first = Math.Min(player.RatesMonth, player.HistoryMonth) + 1;
            for (int key = first; key <= now; key++)
            {
                int year = (key - 1) / 12, month = (key - 1) % 12 + 1;
                var when = new DateTime(year, month, 1);

                if (key > player.RatesMonth && now - key < MaxDriftMonths)
                {
                    MarketRates.Drift(player, Random, CityExeTable.Count,
                                      Found(MarketRates.Aztec, when), Found(MarketRates.Inca, when));
                    player.RecoverGoodsRates();   // 교역품별 시세(모드)가 100 쪽으로 돌아온다
                    player.DecayGoodsSold();      // 도시에 풀린 교역품이 팔려 나간다
                }

                // 모드 「모든 도시 등장」을 켜 둔 동안 신도시 이벤트가 탄 도시는 남긴다 — 모드를 꺼도 지도에 그대로 선다(요청).
                // 대본 도시 표(서 있음)에 적으면 날짜 셈보다 먼저라 그대로 남고 세이브에도 함께 실린다.
                if (Local.Settings.GameSettings.AllCities)
                    foreach (int city in CityFounding.DueBy(when))
                        if (!player.ScriptedCities.ContainsKey(city) && !CityFounding.NeverFounded.Contains(city))
                            player.SetScriptedCity(city, true);

                if (key > player.HistoryMonth)
                {
                    // 한참 밀린 달(옛 세이브)은 알리지 않는다 — 수십 건이 한꺼번에 뜬다.
                    bool tell = now - key < 12;
                    if (tell) TellVoyagerFinds(player, when);
                    RunVoyagerGoods(player, when, when, tell);
                    // 공략은 알리지 않는 달에도 적어 둔다 — 모드 「향상된 연표」가 싣는다.
                    History?.RunMonth(player, year, month, CityRows, Nations, Found, (voyager, city) =>
                    {
                        player.NoteConquest(when, HistoryVoyages.NameOf(voyager), city, CityRows?.NationOf(city) ?? -1);
                        if (tell) TellVoyagerCapture(voyager, city);
                    });
                    HistoryRumors.RunMonth(player, when);   // 더해 넣은 역사 소문(1507년 제노바 따위)
                    RunVoyagerReports(player, when, when, tell);
                }

                // 함대가 옮긴 병은 반년이면 가라앉는다 — 역사 대본이 건 병은 대본이 푼다.
                player.EasePlague(key, PlagueMonths);
            }
            player.SetRatesMonth(now);
            player.SetHistoryMonth(now);
        }
        finally
        {
            _catchingUp = false;
        }
    }

    private Player? _reportsFor;
    private int _reportsKey;

    /// <summary>
    /// 역사 항해자가 막 한 일들 — 지도 창이 꺼내 「%s%s [%s]%s 발견했습니다」(<c>0x00538490</c>) ·
    /// 「… 공략했습니다」(<c>0x005387C0</c>) · 「… 보고했습니다」(<c>0x00538CF0</c>)를 띄운다.
    /// </summary>
    public Queue<(string Who, string What, string Did)> VoyagerReports { get; } = new();

    /// <summary>
    /// 그 달에 역사 항해자가 찾은 것을 알린다 — 대본의 <c>01 0B</c>(<c>0x00408829</c>).
    /// </summary>
    /// <remarks>
    /// 알림은 이름을 올리기(<c>0x004AAC10</c>) <b>앞</b>에 뜨고, 보는 것은 둘뿐이다 — 발견물 깃발 <c>0x04</c>
    /// (자리로 잡히는 것, 표 <c>+0x20</c> 이 0)와 <b>칸 2 가 비었는지</b>(아직 아무도 보고하지 않았다).
    /// 그래서 내가 먼저 찾아 두었어도 보고 전이면 뜬다.
    /// </remarks>
    private void TellVoyagerFinds(Player player, DateTime when)
    {
        if (Voyagers is not { } voyagers || Discoveries is not { } log) return;

        var told = new HashSet<(int, int)>();
        foreach (var voyage in voyagers.All)
        {
            if (voyage.On != when || !told.Add((voyage.Voyager, voyage.Discovery))) continue;
            if (log.Table.Find(voyage.Discovery) is not { } row || row.Indirect) continue;
            if (player.HasAnnounced(row.Id) || player.Scooped.ContainsKey(row.Id)) continue;
            VoyagerReports.Enqueue((HistoryVoyages.NameOf(voyage.Voyager), row.Name, "발견했습니다"));
        }
    }

    /// <summary>
    /// 그 사이에 역사 항해자가 찾아 판매가 켜진 교역품 — 대본의 <c>01 15</c>(<c>0x004088D8</c>).
    /// </summary>
    /// <remarks>
    /// 판매 깃발 <c>0x0058BAB0</c> 은 대본 주인을 안 가리고 켜진다. 처음 켤 때만 「%s%s [%s]%s 발견했습니다」
    /// (<c>0x00538548</c>)가 뜬다. 발견물과 이름이 같으면 <see cref="TellVoyagerFinds"/> 와 글이 겹쳐 한 번만 넣는다.
    /// </remarks>
    private void RunVoyagerGoods(Player player, DateTime from, DateTime through, bool tell)
    {
        if (Voyagers is not { } voyagers) return;

        foreach (var open in voyagers.GoodsOpens)
        {
            if (open.On < from || open.On > through || !player.ActivateGoods(open.Goods) || !tell) continue;
            if (Goods?.Find(open.Goods)?.Name is not { Length: > 0 } name) continue;

            var told = (HistoryVoyages.NameOf(open.Voyager), name, "발견했습니다");
            if (!VoyagerReports.Contains(told)) VoyagerReports.Enqueue(told);
        }
    }

    /// <summary>역사 항해자가 도시를 제 나라 것으로 만들었다 — 대본의 <c>21 08 [도시] 00</c>(<c>0x00409B11</c>).</summary>
    private void TellVoyagerCapture(int voyager, int city) =>
        VoyagerReports.Enqueue((HistoryVoyages.NameOf(voyager), CityName(city), "공략했습니다"));

    /// <summary>
    /// 그 사이에 든 역사 항해자의 발표(<c>3F</c>, <c>0x0040AF28</c>)를 돌린다.
    /// </summary>
    /// <remarks>
    /// 원본은 발견물을 통째로 훑어 <b>칸 1 이 제 이름이고 칸 2 가 빈 것</b>을 제 이름으로 발표한다
    /// (<c>0x004AACA0</c>). 칸 1 은 비었을 때만 적히므로(<c>0x004AAC65</c>) 그 발견물을 <b>가장 먼저</b> 채간
    /// 사람만 발표하고, 한 번짜리는 주인공이 먼저 찾았으면 아예 이름을 못 올린다(<c>0x004AAC10</c>).
    /// 내가 이미 보고·발표한 것은 <see cref="Player.Scoop"/> 이 거른다 — 먼저 보고한 쪽이 임자다.
    /// </remarks>
    private void RunVoyagerReports(Player player, DateTime from, DateTime through, bool tell)
    {
        if (Voyagers is not { } voyagers || Discoveries is not { } log) return;

        foreach (var report in voyagers.Reports)
        {
            if (report.On < from || report.On > through) continue;

            foreach (var voyage in voyagers.All)
            {
                if (voyage.Voyager != report.Voyager || voyage.On > report.On) continue;
                if (voyagers.FirstTaker(voyage.Discovery) is not { } first || first.Voyager != report.Voyager) continue;
                if (log.Table.Find(voyage.Discovery) is not { } row) continue;
                // 한 번짜리를 내가 먼저 찾았으면 그 사람은 칸 1 에 못 올랐다. 찾은 날을 안 적던 세이브는 먼저로 친다.
                if (row.Once && player.HasFound(row.Id)
                    && (player.FoundDateOf(row.Id) ?? DateTime.MinValue) < first.On) continue;

                string who = HistoryVoyages.NameOf(report.Voyager);
                if (!player.Scoop(row.Id, who, report.On)) continue;
                if (tell) VoyagerReports.Enqueue((who, row.Name, "보고했습니다"));
            }
        }
    }

    /// <summary>교역소 표(CDS_95.EXE). 지역 공통품 · 기준가 · 도시 특산가다.</summary>
    public TradeTable? Trade =>
        Once(ref _trade, ref _tradeTried, TradeTable.Open, () => TradeTable.LastError, "교역소 표");

    private TradeTable? _trade;
    private bool _tradeTried;

    /// <summary>술집 소문 표(CDS_95.EXE <c>0x00525078</c>). 「정보를 듣는다」가 쓴다.</summary>
    public RumorTable? Rumors =>
        Once(ref _rumors, ref _rumorsTried, RumorTable.Open, () => RumorTable.LastError, "소문 표");

    private RumorTable? _rumors;
    private bool _rumorsTried;

    /// <summary>술 표(CDS_95.EXE). 술집이 그 고장에서 파는 술과 값이다.</summary>
    public DrinkTable? Drinks =>
        Once(ref _drinks, ref _drinksTried, DrinkTable.Open, () => DrinkTable.LastError, "술 표");

    private DrinkTable? _drinks;
    private bool _drinksTried;

    /// <summary>EXE 도시 표(문화권·시장 물건). 시장과 여관이 같이 쓴다.</summary>
    /// <remarks>
    /// 게임 중 바뀐 나라·규모(역사 대본)를 덮어 읽도록 주인공을 이어 두고, 꺼낼 때마다 밀린 달을 먼저 센다
    /// (<see cref="CatchUpMonths"/>) — 성문·도시정보가 그 달의 나라를 본다.
    /// </remarks>
    public CityExeTable? CityRows
    {
        get
        {
            var rows = Once(ref _cityRows, ref _cityRowsTried, CityExeTable.Open,
                            () => CityExeTable.LastError, "EXE 도시 표");
            if (rows == null) return null;
            rows.LivePlayer ??= () => Player;
            CatchUpMonths();
            return rows;
        }
    }

    /// <summary>
    /// 시설 화자표(CDS_95.EXE). 어느 건물에서 누가 말을 거는지 — 문화권마다 다르다.
    /// </summary>
    public SpeakerFaceTable? Speakers =>
        Once(ref _speakers, ref _speakersTried, SpeakerFaceTable.Open,
             () => SpeakerFaceTable.LastError, "화자표");

    /// <summary>돛 효율표(CDS_95.EXE). 배 속도를 잴 때 쓴다.</summary>
    public SailTable? Sails =>
        Once(ref _sails, ref _sailsTried, SailTable.Open, () => SailTable.LastError, "돛 효율표");

    /// <summary>
    /// 발견물. 배가 어디에 서면 무엇이 발견되는지가 여기서 온다.
    /// </summary>
    /// <remarks>힌트 표는 없어도 연다 — 그때는 힌트로 열리는 것만 안 뜬다.</remarks>
    public DiscoveryLog? Discoveries
    {
        get
        {
            if (_discoveries != null || _discoveriesTried) return _discoveries;
            _discoveriesTried = true;
            if (Directory.Length == 0) return null;

            var table = DiscoveryTable.Open(Directory);
            if (table == null)
            {
                Debug.WriteLine($"[Game] 발견물 표 없음: {DiscoveryTable.LastError}");
                return null;
            }
            // 모드 「괴물 다시 만나기」가 매듭지은 괴물 사건을 되살릴지 가리는 물음 — 대본에 괴물 해전(0D 0D)이 있는지.
            DiscoveryLog.FightsMonster = id => Disev.DisevRunner.FightsMonster(this, id);
            return _discoveries = new DiscoveryLog(table, Hints, Voyagers);
        }
    }

    /// <summary>
    /// 역사 항해자 열넷(<c>HISTCHR.CDS</c>) — 이 게임의 <b>유일한 경쟁자</b>다.
    /// </summary>
    /// <remarks>
    /// 못 읽어도 게임은 돈다 — 그때는 아무도 선수를 치지 않아 발견물이 늘 열려 있다.
    /// </remarks>
    public HistoryVoyages? Voyagers =>
        Once(ref _voyagers, ref _voyagersTried, HistoryVoyages.Open,
             () => HistoryVoyages.LastError, "역사 항해자");

    /// <summary>도시 그림에 서 있는 마을 사람 표 — 누르면 그 고장 이야기를 한다.</summary>
    public TownFolkTable? TownFolk =>
        Once(ref _townFolk, ref _townFolkTried, TownFolkTable.Open,
             () => TownFolkTable.LastError, "마을 사람 표");

    private TownFolkTable? _townFolk;
    private bool _townFolkTried;

    /// <summary>여급 표 — 술집에 서는 127명. 궁합이 여기서 나온다.</summary>
    public BarmaidTable? Barmaids =>
        Once(ref _barmaids, ref _barmaidsTried, BarmaidTable.Open,
             () => BarmaidTable.LastError, "여급 표");

    /// <summary>펼친 책 그림(<c>asset/openbook</c>) — 도서관에서 힌트를 읽을 때 뜬다. 게임 폴더의 OPENBOOK.CDS 는 안 읽는다.</summary>
    public OpenBookArt? Book =>
        Once(ref _book, ref _bookTried, OpenBookArt.Open,
             () => OpenBookArt.LastError, "펼친 책 그림");

    /// <summary>일기토 그림(FIGHTER.CDS) — 제독 한 벌과 상대 여덟 벌.</summary>
    public FighterSprites? Fighters =>
        Once(ref _fighters, ref _fightersTried, FighterSprites.Open,
             () => FighterSprites.LastError, "일기토 그림");

    /// <summary>
    /// 발견했을 때 뜨는 그림 — <c>asset/dstill</c> 의 png 다(<see cref="DiscoveryStillFiles"/>). 게임 폴더의 DSTILL.CDS 는 안 읽는다.
    /// 그 번호의 그림이 없으면 글만 낸다.
    /// </summary>
    public IStillSource Stills => DiscoveryStillFiles.Source;

    /// <summary>발견 대본이 트는 움직이는 그림(DISCOVER.CDS) — 존왕의 술잔 따위.</summary>
    public DiscoveryClips? Clips =>
        Once(ref _clips, ref _clipsTried, DiscoveryClips.Open,
             () => DiscoveryClips.LastError, "발견 애니메이션");

    /// <summary>화면에 겹쳐 도는 동그란 애니메이션(MPEFFECT.CDS).</summary>
    public EffectAnim? Effects =>
        Once(ref _effects, ref _effectsTried, EffectAnim.Open,
             () => EffectAnim.LastError, "애니메이션");

    /// <summary>
    /// 지도 위에 통째로 겹쳐 도는 사건 애니메이션(EVANIME.CDS) — 회오리·폭풍·눈보라·덤불.
    /// </summary>
    public EventAnimation? EventAnims =>
        Once(ref _eventAnims, ref _eventAnimsTried, EventAnimation.Open,
             () => EventAnimation.LastError, "사건 애니메이션");

    /// <summary>술집 손님 그림. 못 읽으면 손님만 안 선다.</summary>
    public TavernGuests? Guests =>
        Once(ref _guests, ref _guestsTried, TavernGuests.Open,
             () => TavernGuests.LastError, "손님 그림");

    /// <summary>인물 밑표(CDS_95.EXE). 세이브에 없는 인물의 나라·직업이 여기서 온다.</summary>
    public PersonTemplate? PersonTemplates =>
        Once(ref _templates, ref _templatesTried, PersonTemplate.Open,
             () => PersonTemplate.LastError, "인물 밑표");

    /// <summary>대본 화자 이름(일본어) → 후원자·인물 번호(CDS_95.EXE).</summary>
    public Table.SpeakerNameTable? SpeakerNames =>
        Once(ref _speakerNames, ref _speakerNamesTried, Table.SpeakerNameTable.Open, () => "", "화자 이름표");

    /// <summary>WORLD.CDS 칸. 지도 창 없이 뭍인지 볼 때 쓴다 — 인물 이동의 끝점을 잡는다.</summary>
    public WorldCells? Cells =>
        Once(ref _cells, ref _cellsTried, WorldCells.Open, () => WorldCells.LastError, "WORLD.CDS 칸");

    /// <summary>건물 사진(MPCG.CDS). 건물에 들어갈 때 뜨는 타원 사진이다.</summary>
    public BuildingPhoto? Photos =>
        Once(ref _photos, ref _photosTried, BuildingPhoto.Open,
             () => BuildingPhoto.LastError, "건물 사진");

    /// <summary>아이템 설명문. 없으면 설명 자리가 빈 채로 뜬다.</summary>
    public ItemDescriptions? ItemText =>
        Once(ref _itemText, ref _itemTextTried, ItemDescriptions.Open,
             () => ItemDescriptions.LastError, "아이템 설명문");

    /// <summary>발견물 설명문(<c>0x0057AA78</c>). 백과사전 오른쪽 면에 뜬다.</summary>
    public DiscoveryDescriptions? DiscoveryText =>
        Once(ref _discoveryText, ref _discoveryTextTried, DiscoveryDescriptions.Open,
             () => DiscoveryDescriptions.LastError, "발견물 설명문");

    /// <summary>
    /// 사건 스틸(<c>EVSTILL.CDS</c>) 열여섯 장 — 난파 · 폭풍 · 반란 · 게임 끝 따위다.
    /// </summary>
    /// <remarks>
    /// 발견물 스틸(<see cref="Stills"/>, <c>DSTILL.CDS</c>)과 <b>짜임이 같고 파일만 다르다</b>.
    /// 이벤트 대본의 「EVSTILL 이미지 표시」와 반란 · 게임 끝 화면이 이것을 쓴다.
    /// </remarks>
    public DiscoveryStills? EventStills =>
        Directory.Length == 0 ? null
        : _eventStills ??= DiscoveryStills.Open(Directory, "EVSTILL.CDS");

    private DiscoveryStills? _eventStills;

    /// <summary>아이템 그림. asset/item 만 있으면 게임 폴더가 없어도 나온다.</summary>
    public ItemArt? ItemPictures => _itemArt ??= ItemArt.Open(Directory);

    /// <summary>
    /// 초상화(MALE.CDS · FEMALE.CDS). 게임 폴더를 몰라도 연다 — 우리 asset 폴더에도 있다.
    /// </summary>
    public Portraits? Faces
    {
        get
        {
            if (_faces != null || _facesTried) return _faces;
            _facesTried = true;

            _faces = Portraits.Open(Directory);
            if (_faces == null) Debug.WriteLine($"[Game] 초상화 없음: {Portraits.LastError}");
            return _faces;
        }
    }

    /// <summary>초상화를 다음에 다시 읽게 한다 — 게임 안에서 초상화를 더했을 때(여급 수첩 「얼굴 바꾸기」).</summary>
    public void ReloadFaces()
    {
        _faces = null;
        _facesTried = false;
    }

    /// <summary>
    /// 인물표 — 술집에 앉은 사람과 부하의 신상이 여기서 온다.
    /// </summary>
    /// <remarks>
    /// <b>세이브를 보지 않는다.</b> 같이 깔린 <c>인물표.json</c>(<see cref="PersonTable"/>)이
    /// 원본이라 <c>SAVEDATA.CDS</c> 가 없어도 술집에 사람이 선다. 개발 창에서 표를 고치면
    /// <see cref="PersonTable.Revision"/> 이 올라가 다음에 물을 때 새로 읽는다.
    /// </remarks>
    public TavernRoster? Roster
    {
        get
        {
            if (World is not { } world) return null;

            world.Advance(Player.Date);

            // 해가 바뀌면 나이 문에 드나드는 사람이 생기므로 해도 열쇠에 넣는다 —
            // 일곱 살이던 후안·데·에스칸데가 1491년에 술집에 앉는 것이 이 때문이다.
            int year = Player.Date.Year;
            if (_roster != null && _rosterWalk == (world.Revision, year)) return _roster;

            _rosterWalk = (world.Revision, year);
            _roster = TavernRoster.From(world.People,
                                        r => world.Table.ActiveOn(r, year),
                                        r => world.Table.AgeOn(r, year));
            return _roster;
        }
    }

    /// <summary>
    /// 인물이 옮겨 다니는 세상. 표가 고쳐지면 새로 연다.
    /// </summary>
    /// <remarks>
    /// 날짜를 따라잡는 것은 <see cref="Roster"/> 가 물을 때다 — 굴림이 씨를 뿌린 주사위라
    /// 언제 따라잡아도 같은 세상이 되므로 시계에 손을 걸어 둘 까닭이 없다.
    /// </remarks>
    /// <summary>
    /// 그 도시가 <b>지금</b> 지도에 서 있는지.
    /// </summary>
    /// <remarks>
    /// 신대륙 식민 도시 스물셋은 켤 때 없고 해가 가야 하나씩 선다
    /// (<see cref="CityFounding"/>). 산타마르타·리마는 걷어 줄 이벤트가 아예 없어 끝까지
    /// 안 서고, 멕시코는 아스텍을 무너뜨리는 발견 이벤트(263)로만 선다(<c>Player.ScriptedCities</c>).
    /// </remarks>
    public bool CityStanding(int city) => CityFounding.Standing(city, Player.Date, Player.ScriptedCities);

    /// <summary>그 후원자를 만난 적이 있는지 — 후원자 번호로 본다. 표에 없는 사람만 이름으로 물러선다.</summary>
    public bool HasMetPatron(string name) =>
        Sponsors?.FindByName(name) is { } row ? Player.HasMetSponsor(row.Index) : Player.HasMet(name);

    /// <summary>그 후원자를 만난 것으로 적는다(<see cref="HasMetPatron"/>).</summary>
    public void MeetPatron(string name)
    {
        if (Sponsors?.FindByName(name) is { } row) Player.MeetSponsor(row.Index);
        else Player.Meet(name);
    }

    /// <summary>
    /// 그 도시를 <b>아는지</b> — 지도에 뜨는지.
    /// </summary>
    /// <remarks>
    /// 유럽·지중해 101곳은 켤 때부터 알고(<see cref="CityExeTable.KnownAtStart"/>),
    /// 나머지는 가까이 가야 안다(<see cref="Player.Know"/>). 원본의 도시 레코드
    /// <c>+0x04</c> 비트 0 이다.
    /// </remarks>
    public bool CityKnown(int city) =>
        (CityRows?.KnownAtStart(city) ?? true) || Player.Knows(city);

    /// <summary>그 도시가 <b>지금 지도에 보이는가</b> — 서 있고, 알고 있어야 한다.</summary>
    public bool CityVisible(int city) => CityStanding(city) && CityKnown(city);

    /// <summary>
    /// 인물 세상을 버린다 — 다음에 물을 때 시작 날부터 다시 따라잡는다.
    /// </summary>
    /// <remarks>
    /// 세상은 앞으로만 간다(<see cref="PersonWorld.Advance"/>). 개발 창에서 해를 <b>되돌렸을</b> 때 부른다.
    /// </remarks>
    public void ResetWorld()
    {
        _world = null;
        _worldRevision = -1;
        _roster = null;
        _rosterWalk = (-1, -1);
    }

    public PersonWorld? World
    {
        get
        {
            // 표가 고쳐졌거나, 판이 갈렸거나(NEW GAME 은 주인공을 갈아 끼우고 불러오기는 Loads 를 올린다),
            // 날짜가 뒤로 갔으면 새로 짓는다 — 세상은 앞으로만 가므로(PersonWorld.Advance) 이른 세이브를
            // 불러오면 사람들이 늦은 판 자리에 얼어붙어 그 날짜를 지날 때까지 안 움직였다.
            if (_world != null && _worldRevision == PersonTable.Revision
                && ReferenceEquals(_worldPlayer, Player) && _worldLoads == Player.Loads
                && Player.Date >= _world.AsOf) return _world;

            var table = PersonTable.Open();
            _worldRevision = PersonTable.Revision;
            _worldPlayer = Player;
            _worldLoads = Player.Loads;
            _roster = null;
            _rosterWalk = (-1, -1);

            if (table.IsEmpty)
            {
                Debug.WriteLine($"[Game] 인물 표가 비었습니다: {PersonTable.LastError}");
                return _world = null;
            }
            // 역사 항해자 열넷은 주사위가 아니라 제 대본대로 움직인다 — 대본을 물려준다.
            _world = new PersonWorld(table, CityRows, Buildings,
                                     Support.Local.Models.Player.StartDate,
                                     Voyagers, Discoveries?.Table, Cells);
            // 판에 딸린 사람들(누적 캐릭터 276~280)을 다시 앉힌다 — 원본은 그 인물 레코드를 세이브에
            // 그대로 적어(0x00431E90) 불러와도 남는데, 우리는 세상을 새로 지으므로 지을 때마다 다시 건다.
            // 해전 뒤 수도로 돌려보낸 일도 따라잡을 때 그날마다 다시 한다(0x00432400).
            _world.Recalls = Player.Recalls;
            WorldBuilt?.Invoke(_world);
            // 처형한 사람은 세상을 새로 지어도 안 돌아온다(0x00432180(0) 이 세이브에 남는 것과 같다).
            // <b>누적 캐릭터를 앉힌 뒤에</b> 덮는다 — 앞에서 덮으면 AccData.Place 가 등장 칸을 1 로 되돌려
            // 술집 일기토에서 처형한 옛 제독이 불러올 때마다 여관에 다시 앉았다. 행적 되짚기도 그 사람은 건너뛴다.
            var player = Player;
            foreach (var row in _world.People)
            {
                if (player.Executed.Contains(row.Id)) row.Appear = 0;
                // 대본(77 0D)이 고용 가능으로 바꾼 사람 — 부탁을 들어준 보답이다.
                if (player.HireUnlocked.Contains(row.Name)) row.Hire = PersonTable.Hireable;
            }
            if (_world.Replay is { } replay)
            {
                replay.Gone = id => player.Executed.Contains(id);
                // 이미 튼 줄 수를 되돌리고, 새로 튼 것을 주인공 쪽에 적는다 — 원본은 대본 위치(인물 +0x114)를 세이브에 적는다.
                foreach (var (person, lines) in player.AccPlayed) replay.SetPlayed(person, lines);
                replay.Advanced = player.SetAccPlayed;
            }
            return _world;
        }
    }

    /// <summary>
    /// 인물 세상을 새로 지은 직후에 부른다(아직 날짜를 따라잡기 전이다). 누적 캐릭터를 다시 앉히는 자리다.
    /// </summary>
    public Action<PersonWorld>? WorldBuilt { get; set; }

    /// <summary>
    /// 일기토에 이긴 뒤 그 인물을 <b>처형한다</b> — 등장 칸을 0 으로 두고(<c>0x004AA35D</c> 의
    /// <c>0x00432180(0)</c>) 주인공 쪽에도 적어 세이브에 남긴다.
    /// </summary>
    public void Execute(int person)
    {
        Player.Execute(person);
        if (World?.People.FirstOrDefault(r => r.Id == person) is { } row) row.Appear = 0;
    }

    /// <summary>
    /// 그 건물에서 말을 거는 사람의 얼굴. 없으면 null 이다.
    /// </summary>
    /// <remarks>
    /// 화자표(<see cref="Speakers"/>)에서 번호를 집어 초상화를 푼다. 원본도 시설에
    /// 들어설 때 <c>[건물코드][문화권]</c> 으로 한 번 집어 시설 객체에 넣어 둔다
    /// (<c>0x004A2500</c>).
    /// </remarks>
    /// <param name="buildingCode">건물 코드(항구 0 · 조선소 6 · 도서관 8 …).</param>
    /// <param name="culture">그 마을 문화권 번호.</param>
    /// <summary>
    /// 인물 <b>번호</b>로 그 사람의 초상을 꺼낸다 — 남자·여자 묶음을 부르는 쪽이 고르지 않는다.
    /// </summary>
    /// <remarks>
    /// 원본도 번호만 넘긴다. 인물 밑표가 얼굴 번호(<c>+0x08</c>)와 여자 얼굴인지(<c>+0x0C</c>)를 같이 들고 있어,
    /// 대사 창(<c>0x00478280</c>)이 둘을 함께 읽어 <c>MALE.CDS</c> · <c>FEMALE.CDS</c> 를 가른다.
    /// </remarks>
    /// <summary>
    /// 그 자리 부하의 인물 줄 — <b>인물 번호로</b> 찾는다(요청 — 이름은 번역 · 고친 이름 · 같은 이름에 어긋난다).
    /// 번호를 모르는 자리(옛 세이브)만 이름으로 물러선다. 비었으면 null.
    /// </summary>
    public PersonTable.Row? MateRow(int slot)
    {
        string name = Player.MateAt(slot);
        if (name.Length == 0) return null;
        int id = Player.MateIdAt(slot);
        if (id >= 0)
            return World?.People.FirstOrDefault(r => r.Id == id) ?? PersonTable.Open().Find(id);
        return World?.People.FirstOrDefault(r => r.Name == name) ?? PersonTable.Open().FindByName(name);
    }

    /// <summary>함대에 탄 부하들의 인물 줄(빈 자리는 빼고) — 언어 · 기능을 견줄 때 쓴다.</summary>
    public List<PersonTable.Row> MateRows() =>
        [.. Enumerable.Range(0, Player.MaxMates).Select(MateRow).OfType<PersonTable.Row>()];

    /// <summary>
    /// 번호가 없는 부하 자리를 이름으로 한 번 찾아 채운다 — 인물 번호 칸이 없던 옛 세이브를 불러왔을 때다.
    /// </summary>
    public void FillMateIds()
    {
        var table = PersonTable.Open();
        for (int slot = 0; slot < Player.MaxMates; slot++)
        {
            string name = Player.MateAt(slot);
            if (name.Length == 0 || Player.MateIdAt(slot) >= 0) continue;
            if (table.FindByName(name) is { } row) Player.SetMate(slot, name, row.Id);
        }
    }

    /// <summary>
    /// 그 도시 사람들이 쓰는 말(언어 번호) — 지금 다스리는 나라의 말과 <b>처음 나라</b>(도시 표)의 말. 남의 땅이 되어도 고장 사람은
    /// 제 말을 쓴다(제보 — 제노바 땅이 된 항주에서 중국어 3 인데 로망스어로만 쳐서 대사가 뭉개졌다). 원본은 다스리는 나라의 말만 본다.
    /// </summary>
    public List<int> CityLanguages(int city)
    {
        var langs = new List<int>(2);
        if (CityRows is not { } rows || Nations is not { } nations) return langs;
        foreach (int nation in new[] { rows.NationOf(city), rows.StartNationOf(city) })
            if (nations.Find(nation)?.Language is int lang && lang >= 0 && lang < Skill.Languages.Length && !langs.Contains(lang))
                langs.Add(lang);
        return langs;
    }

    public uint[]? PersonFace(int id) =>
        PersonTemplates?.Find(id) is { } t ? Faces?.TryGetBgra(t.Face, t.Female) : null;

    /// <summary>
    /// 그 인물이 일기토 상대로 설 때의 몸짓 그림 벌(1~8) — 나라 → 수도 → 그 도시 문화권으로 고른다(<c>0x004A88EA</c>).
    /// 나라 · 수도를 모르면 1(유럽)이다.
    /// </summary>
    public int DuelSetOf(int person)
    {
        int nation = PersonTemplates?.Find(person)?.Nation ?? -1;
        int capital = nation >= 0 && Nations?.Find(nation) is { } n ? n.Capital : -1;
        int culture = capital >= 0 ? CityRows?.CultureOf(capital) ?? -1 : -1;
        return culture >= 0 ? Local.Helpers.FighterSprites.SetForCulture(culture) : 1;
    }

    /// <summary>인물표 한 줄의 초상 — 얼굴 번호와 여자 얼굴 칸을 그 줄에서 같이 읽는다.</summary>
    public uint[]? PersonFace(PersonTable.Row who) => Faces?.TryGetBgra(who.Face, who.Female);

    /// <summary>
    /// 일기토 판 오른쪽에 걸 내 쪽 얼굴 — <b>부관이 대신 나갔으면 부관</b>, 아니면 나이에 맞춘 제독 초상이다.
    /// 부관 얼굴을 못 구하면 제독 것으로 물러선다.
    /// </summary>
    public uint[]? DuelFace(Player.MateInfo? stand) =>
        (stand is { } mate ? MateFace(mate) : null)
        ?? Faces?.TryGetBgra(Local.Helpers.PortraitAges.At(Player.Face, Player.Age, false, Faces), female: false);

    /// <summary>
    /// 부하의 초상. 신상에는 이름과 얼굴 번호뿐이라 <b>이름으로 인물을 되짚어</b> 여자 얼굴인지 가른다.
    /// 얼굴이 없으면(<c>0xFFFF</c>) null.
    /// </summary>
    public uint[]? MateFace(in Player.MateInfo who)
    {
        if (who.Face is < 0 or >= 0xFFFF) return null;
        bool female = PersonRowOf(who)?.Female == true;
        return Faces?.TryGetBgra(who.Face, female);
    }

    /// <summary>
    /// 부하 자료의 인물 줄 — 인물 번호(<see cref="Player.MateInfo.Person"/>)로 찾고, 번호를 모르는 옛 자료만 이름으로 찾는다.
    /// </summary>
    public PersonTable.Row? PersonRowOf(in Player.MateInfo who)
    {
        int id = who.Person;
        string name = who.Name;
        return id >= 0
            ? World?.People.FirstOrDefault(r => r.Id == id) ?? PersonTable.Open().Find(id)
            : World?.People.FirstOrDefault(r => r.Name == name) ?? PersonTable.Open().FindByName(name);
    }

    /// <summary>
    /// <b>부관</b>(부하 첫 자리)의 얼굴. 부관이 없거나 신상을 못 찾으면 <b>뱃사람(MALE #299)</b>이다.
    /// </summary>
    /// <remarks>
    /// 대원이 대신 말하는 자리는 죄다 이 얼굴을 쓴다 — 성문에서 문지기 말을 못 알아들어
    /// 한 마디 덧붙일 때, 쳐들어가기 전에 되물을 때가 그렇다.
    ///
    /// 원본의 말 창 <c>0x00478280</c> 은 얼굴 <c>0x12B</c>(299)에서 시작해, 넘겨받은 사람이 제독
    /// 객체가 아니면 그 사람 얼굴로 바꾼다. <c>0x0047CC60(0, 1)</c> 이 부관이 없으면 제독 객체를
    /// 넘기므로 그때는 뱃사람 얼굴이 선다(볼트 81).
    /// </remarks>
    public uint[]? AideFace
    {
        get
        {
            if (MateInfoAt(0) is { } who && MateFace(who) is { } face)
                return face;
            return Faces?.TryGetBgra(SailorFace, female: false);
        }
    }

    /// <summary>부하 첫 자리(부관)가 있으면 그 얼굴, 없으면 null — 부관이 있을 때만 얼굴을 걸고 말하는 창이 쓴다.</summary>
    public uint[]? MateSpeaks => Player.MateAt(0).Length > 0 ? AideFace : null;

    /// <summary>부관이 없을 때 말하는 뱃사람 얼굴 번호(<c>0x00478280</c> 의 <c>0x12B</c>).</summary>
    public const int SailorFace = 299;

    public uint[]? SpeakerFace(int buildingCode, int culture)
    {
        if (Speakers is not { } speakers) return null;

        int face = speakers.FaceOf(buildingCode, culture);
        // 여관 주인은 여자다 — 표의 성별 칸이 어느 CDS 에서 꺼낼지 일러 준다.
        // 주인 얼굴로 적어 둔다 — 이 얼굴로 나가는 대사는 말 수준만큼 뭉개진다(Town.KeeperTongue).
        return face < 0 ? null : Town.KeeperTongue.Mark(Faces?.TryGetBgra(face, speakers.IsFemale(buildingCode)));
    }

    /// <summary>
    /// 그 부하의 신상. 우리 세이브에 적어 둔 것을 먼저 보고, 없으면(판 20 앞에 들인 부하)
    /// 게임 세이브의 인물표에서 채워 <b>그 자리에서 적어 둔다</b> — 한 번 채우면 다음부터는
    /// 우리 것만으로 뜬다.
    /// </summary>
    /// <summary>
    /// 그 이름의 사람 — 술집 · 여관에 앉은 사람이 아니면 인물 표에서 바로 찾는다.
    /// </summary>
    /// <remarks>
    /// 대본이 부하로 앉히는 사람(신대륙의 통역 둘)은 소재지가 없어 술집 목록(<see cref="Roster"/>)에 없다 —
    /// 예전에는 여기서 못 찾아 인물정보에 얼굴이 안 나오고, 술집에서 말을 옮겨 주지도 않았다.
    /// </remarks>
    private TavernRoster.Person? FindPerson(string name)
    {
        if (Roster?.Find(name) is { } seated) return seated;
        if (name.Length == 0 || World is not { } world) return null;
        if (world.People.FirstOrDefault(r => r.Name == name) is not { } row) return null;
        return TavernRoster.PersonOf(row, world.Table.AgeOn(row, Player.Date.Year));
    }

    /// <summary>
    /// 그 자리 부하의 자료 — 자리의 <b>인물 번호로</b> 찾는다. 적어 둔 것이 없으면 인물 표에서 베껴 적어 둔다. 비었으면 null.
    /// </summary>
    public Player.MateInfo? MateInfoAt(int slot)
    {
        if (Player.MateAt(slot).Length == 0) return null;
        if (Player.MateInfoAt(slot) is { } mine) return mine;
        if (MateRow(slot) is not { } row || World is not { } world) return null;

        var filled = Town.Tavern.MateInfoOf(TavernRoster.PersonOf(row, world.Table.AgeOn(row, Player.Date.Year)));
        Player.RememberMate(filled);
        return filled;
    }

    public Player.MateInfo? MateInfo(string name)
    {
        // 부하 자리에 앉은 이름이면 자리의 번호로 찾는다.
        for (int slot = 0; slot < Player.MaxMates; slot++)
            if (Player.MateAt(slot) == name && name.Length > 0) return MateInfoAt(slot);
        if (Player.MateInfoOf(name) is { } mine) return mine;
        if (FindPerson(name) is not { } person) return null;

        var filled = Town.Tavern.MateInfoOf(person);
        Player.RememberMate(filled);
        return filled;
    }

    /// <summary>
    /// 힌트 이름. 게임 표를 읽었으면 그것으로, 아니면 우리 DB 것으로, 그것도 없으면 번호로 낸다.
    /// </summary>
    /// <summary>
    /// 그 힌트가 가리키는 발견물 이름 — 같은 번호를 쓰는 것(기제의 피라미드 · 스핑크스)은 가운뎃점으로 잇는다.
    /// 정보 제공 등급 「상세」가 아니거나 가리키는 것이 없으면 빈 글이다(원본 힌트 일람에는 없는 값).
    /// </summary>
    public string HintDiscoveryNames(int id)
    {
        if (!Local.Settings.GameSettings.Shows(Local.Settings.GameSettings.InfoDetailed)) return "";
        if (Hints?.Find(id) is not { } hint || hint.Discovery < 0 || Discoveries?.Table is not { } table) return "";
        return string.Join(" · ", table.Discoveries.Where(r => r.Hint == hint.Discovery && r.Name.Length > 0)
                                       .Select(r => r.Name).Distinct());
    }

    public string HintName(int id)
    {
        if (Hints?.Find(id)?.Name is { Length: > 0 } name) return name;

        if (_hintNames == null)
        {
            _hintNames = [];
            try
            {
                var service = ContainerLocator.Container.Resolve<HintService>();
                service.InitializeAsync(System.IO.Path.Combine(AppContext.BaseDirectory,
                                                               "cdshelper.db")).Wait();
                _hintNames = service.GetAllHintNames();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Game] 힌트 이름 로드 실패: {ex.Message}");
            }
        }
        return _hintNames.TryGetValue(id, out var found) && found.Length > 0 ? found : $"힌트 {id}";
    }

    /// <summary>그 도시의 문화권("이슬람" · "북유럽" …). 모르면 빈 문자열.</summary>
    /// <remarks>
    /// 이름은 앱 DB 에서 나온다. 도구 창에서 손으로 갈아 둔 것이 있으면 그 번호의
    /// 이름으로 낸다(<see cref="CityCultureEdits"/>) — 건물 사진과 술집 손님이 번호가
    /// 아니라 <b>이름</b>으로 갈리기 때문에, 여기까지 따라오지 않으면 얼굴만 바뀌고
    /// 사진은 그대로인 어정쩡한 마을이 된다.
    /// </remarks>
    /// <remarks>
    /// 손으로 갈아 둔 것이 없으면 <b>게임 도시 표의 문화권 번호</b>(<see cref="CityExeTable.CultureOf"/>)의 이름을 낸다.
    /// 앱 DB 의 이름은 열한 도시가 비었거나 어긋나 있다 — 타슈켄트 · 카슈가르 · 시빌 · 호브드 · 카라코룸(중앙아시아),
    /// 통북투 · 카노 · 하르툼(아프리카), 리골(동남아시아), 베라크루스(아메리카)는 빈 글이고 칸디아는 「발칸」이다.
    /// 그 도시들에서는 건물 사진과 술집 손님이 엉뚱한 문화권 것으로 나왔다. 나머지 215 곳은 두 표가 같다.
    /// </remarks>
    public string CultureOf(int city)
    {
        int changed = CityCultureEdits.Of(city);
        if (changed != CityCultureEdits.None) return CityCultureEdits.NameOf(changed);

        string fromGame = CityCultureEdits.NameOf(CityRows?.CultureOf(city) ?? -1);
        return fromGame.Length > 0 ? fromGame : CityTable.CultureOf(city);
    }

    /// <summary>그 도시의 이름. 표에 없으면 번호로 물러선다.</summary>
    public string CityName(int city) => CityTable.NameOf(city);

    /// <summary>
    /// 함대가 내건 나라 — 계약 중이면 <b>후원자의 나라</b>, 아니면 주인공 국적이다(원본 <c>0x005B394C</c>).
    /// </summary>
    /// <remarks>
    /// 원본은 계약을 맺을 때(<c>0x004ADF81</c>) 이 칸을 후원자 vtbl+0x14(<c>0x004AD770</c> — 후원자 표 <c>+0x0C</c> 국적)로
    /// 바꾸고, 계약이 끝나면(<c>0x0044EE7F</c> · <c>0x00477084</c>) 제독 국적으로 되돌린다. 값이 −1 이면 안 바꾼다.
    /// 이 칸을 보는 곳은 셋이다 — 토르데시야스 조약 판정(<c>0x00469880</c>), 조약 문지기 대사의 「○○의 함대」
    /// (<c>0x0046A6C0</c> 이 <c>0x005B3928+0x24</c> 의 나라 이름을 쓴다), 공략한 도시를 넘겨받는 나라(<c>0x004689CE</c>).
    /// 그래서 에스파니아 주인공이 포르투갈 후원자와 계약하면 1494년 뒤에도 포르투갈 항구에 들어가고 에스파니아 항구가 막히며,
    /// 그동안 공략한 도시는 포르투갈령이 된다.
    /// </remarks>
    public int FlagNation =>
        Player.Contract is { } deal && Sponsors?.FindByName(deal.Sponsor) is { Nation: >= 0 } patron
            ? patron.Nation : Player.Nation;

    /// <summary><see cref="FlagNation"/> 의 이름.</summary>
    public string FlagNationName =>
        FlagNation == Player.Nation ? Player.NationName
        : Nations?.Find(FlagNation)?.Name is { Length: > 0 } name ? name : Player.NationName;

    /// <summary>
    /// 화면을 닫을 때 부른다 — 소리를 끄고, 20MB 짜리 도시 그림을 놓는다.
    /// </summary>
    public void Close()
    {
        Bgm.Dispose();
        _cityPics = null;
        _cityPicsTried = false;
    }

    /// <summary>지금 판을 적는다. 적히는 자리는 <see cref="GameSave"/> 참고.</summary>
    /// <param name="slot">고른 칸(1부터, 모드 「세이브 칸 고르기」). 0 이면 돌려 쓰는 칸이다.</param>
    public string Save(bool suspended = false, int slot = 0)
    {
        BeforeSave?.Invoke();
        Aging.OnSave(Player, Random);   // 원본은 제독을 적는 첫머리에서 늙는다(0x0047C680)
        string error = GameSave.Save(Player, suspended, slot: slot);
        // 적고 나면 「아직 저장 안 됨」이 풀린다(0x00479174 · 0x004794A2).
        if (error.Length == 0) Unsaved = false;
        return error;
    }

    /// <summary>
    /// 지금 판을 <b>자동저장</b> 자리에 적는다 — 손으로 적은 것은 안 건드린다.
    /// </summary>
    /// <remarks>
    /// 원본에 없는 것이라 「아직 저장 안 됨」도 안 푼다 — 그 비트는 손으로 적었을 때만
    /// 풀리는 것이 맞다. 새 칸에 적고 <see cref="GameSave.AutoSlots"/> 개를 넘으면 가장 오래된 칸을 지운다.
    /// </remarks>
    public string AutoSave()
    {
        BeforeSave?.Invoke();
        string error = GameSave.Save(Player, suspended: false, path: GameSave.NewAutoPath());
        if (error.Length == 0) GameSave.PruneAutoSaves();
        return error;
    }

    /// <summary>
    /// 적기 바로 앞에 부른다 — 지도 창이 들고 있는 것(하루 눈금·뱃머리·바람·뭍 자리)을 주인공 쪽에 옮겨 둔다.
    /// </summary>
    public Action? BeforeSave { get; set; }

    /// <summary>
    /// 아직 저장하지 않은 판인지(<c>0x005A4D18</c> 비트 <c>0x80</c>) — 중단저장을 불러오면 서고, 저장하면 풀린다.
    /// 도시 「게임 종료」가 이 값을 보고 한 번 더 묻는다(<c>0x00568D38</c>).
    /// </summary>
    public bool Unsaved { get; set; }

    /// <summary>
    /// 표를 처음 쓸 때 한 번만 연다. 폴더를 모르거나 못 열면 <c>null</c> 인 채로 둔다.
    /// </summary>
    private T? Once<T>(ref T? slot, ref bool tried, Func<string, T?> open,
                       Func<string> lastError, string what) where T : class
    {
        if (slot != null || tried) return slot;
        tried = true;
        if (Directory.Length == 0) return null;

        slot = open(Directory);
        if (slot == null) Debug.WriteLine($"[Game] {what} 없음: {lastError()}");
        return slot;
    }

    private CityTable? _cities;
    private CityPictures? _cityPics;
    private CityBuildingTable? _buildings;
    private BookTable? _books;
    private HintTable? _hints;
    private SponsorTable? _sponsors;
    private ItemTable? _items;
    private SailTable? _sails;
    private SpeakerFaceTable? _speakers;
    private NationTable? _nations;
    private GoodsTable? _goods;
    private CityExeTable? _cityRows;
    private DiscoveryLog? _discoveries;
    private OpenBookArt? _book;
    private bool _bookTried;
    private FighterSprites? _fighters;
    private bool _fightersTried;
    private DiscoveryClips? _clips;
    private bool _clipsTried;
    private BarmaidTable? _barmaids;
    private bool _barmaidsTried;
    private TavernRoster? _roster;
    private PersonWorld? _world;

    /// <summary>인물 표를 읽었을 때의 판. 표가 고쳐지면 달라져 세상을 새로 연다.</summary>
    private int _worldRevision = -1;

    /// <summary>세상을 지을 때의 주인공과 불러오기 횟수 — 판이 갈렸는지 본다.</summary>
    private Player? _worldPlayer;
    private int _worldLoads = -1;

    /// <summary>술집 목록을 짤 때 사람들이 서 있던 자리. 누가 움직이면 달라진다.</summary>
    private (int Walk, int Year) _rosterWalk = (-1, -1);
    private Portraits? _faces;
    private EffectAnim? _effects;
    private EventAnimation? _eventAnims;
    private bool _eventAnimsTried;
    private TavernGuests? _guests;
    private PersonTemplate? _templates;
    private Table.SpeakerNameTable? _speakerNames;
    private bool _speakerNamesTried;
    private bool _templatesTried;
    private WorldCells? _cells;
    private bool _cellsTried;
    private BuildingPhoto? _photos;
    private ItemDescriptions? _itemText;
    private DiscoveryDescriptions? _discoveryText;
    private bool _discoveryTextTried;
    private ItemArt? _itemArt;
    private Dictionary<int, string>? _hintNames;

    private bool _cityPicsTried, _buildingsTried, _booksTried, _hintsTried;
    private HistoryVoyages? _voyagers;
    private bool _voyagersTried;
    private bool _sponsorsTried, _itemsTried, _sailsTried, _discoveriesTried;
    private bool _nationsTried, _goodsTried, _cityRowsTried, _facesTried, _speakersTried;
    private bool _effectsTried, _guestsTried, _photosTried, _itemTextTried;
}

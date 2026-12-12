using System.IO;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// 게임 폴더의 BGM 한 곡을 되풀이해 튼다.
/// </summary>
/// <remarks>
/// 파일은 게임 폴더 밑 <c>bgm/TrackNN.mp3</c> 다. 저장소로 복사하지 않고 그 자리에서 읽는다 —
/// 한 벌이 130MB 라 들고 다닐 것이 못 된다. 폴더가 없으면 아무 소리도 내지 않고 넘어간다.
///
/// 트는 손(<see cref="MediaVoice"/>)은 만든 스레드(UI)에 매인다. 창에서 하나 만들어 쓰고 닫을 때 놓는다.
/// </remarks>
public sealed class BgmPlayer : IDisposable
{
    /// <summary>원본을 시작할 때 준비 여부를 확인할 대표 곡.</summary>
    public const int RequiredTrack = TitleTrack;

    /// <summary>타이틀 화면에서 도는 곡.</summary>
    public const int TitleTrack = 23;

    /// <summary>바다에서 도는 곡.</summary>
    public const int SeaTrack = 15;

    /// <summary>도시에 들어가 있는 동안 도는 곡.</summary>
    public const int CityTrack = 10;

    /// <summary>뭍에 올라 말로 다니는 동안 도는 곡.</summary>
    public const int LandTrack = 26;

    /// <summary>육상전이 도는 동안의 곡. 해전도 같은 곡이다.</summary>
    public const int BattleTrack = 28;

    /// <summary>게임이 끝났을 때(CONTINUE? 화면) 도는 곡.</summary>
    public const int GameOverTrack = 8;

    /// <summary>술집에 들어가 있는 동안 도는 곡.</summary>
    public const int TavernTrack = 22;

    /// <summary>
    /// 여급과 맺어지는 자리의 곡 — 소리 1 이라 트랙으로는 3 이다. 설득이 90 을 넘어 여급이 먼저 물어 올 때
    /// (<c>0x00465B1E</c>), 프로포즈(<c>0x00466162</c>), 혼인(<c>0x00465921</c>)이 틀고, 끝나면 술집 곡
    /// (소리 <c>0x14</c>)으로 돌린다(<c>0x00465BBA</c> · <c>0x00466231</c>).
    /// </summary>
    public const int LoveTrack = 1 + SoundToTrack;

    /// <summary>
    /// 일기토가 도는 동안의 곡 — 반란도 이 판으로 치르므로 반란 곡이기도 하다.
    /// </summary>
    /// <remarks>
    /// 일기토 들머리(<c>0x004AA700</c>)가 지금 곡을 멈추고(<c>0x00422A40(-1, 3)</c>) 소리 9 를
    /// 튼다(<c>0x004AA8A0</c> · <c>0x004225A0(9, 0)</c>). 트랙으로는 소리 + 2 = 11 이다.
    /// </remarks>
    public const int DuelTrack = 11;

    /// <summary>교회에 들어가 있는 동안 도는 곡. 나오면 도시 곡으로 돌아간다.</summary>
    public const int ChurchTrack = 16;

    /// <summary>
    /// 왕궁(건물 코드 2)에 들어가 있는 동안 도는 곡 — 소리 <c>0x12</c> 라 트랙으로는 20 이다
    /// (<c>0x00492B25</c>). 유럽 문화권(0·1·2) 도시에서만 바뀐다.
    /// </summary>
    public const int PalaceTrack = 0x12 + SoundToTrack;

    /// <summary>
    /// 해상에서 그 자리에 맞는 곡. 위경도로 구간을 갈라 고른다.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x0048D5D8</c> 을 그대로 옮겼다. 배 자리를 담아 두는 두 값
    /// (<c>0x005B63B0</c> · <c>0x005B63B4</c>)은 <b>칸 좌표에 16 을 곱한 것</b>이다 —
    /// 켜 놓은 원본에서 칸 좌표와 맞대어 비율이 정확히 16 인 것을 확인했다.
    ///
    /// 원본이 견주는 값을 도로 풀면 경계가 다 딱 떨어진다.
    /// <code>
    ///   Y  3888 = 북위 55      X 12778 = 서경 65
    ///   Y  6666 = 북위 30      X 25000 = 동경 45
    ///   Y  7777 = 북위 20      X 23330 = 동경 30
    ///   Y 16112 = 남위 55      X 22330 = 동경 21 · 34430 = 동경 130
    /// </code>
    /// 그래서 규칙이 이렇게 된다.
    /// <code>
    ///   북위 55 위 · 남위 55 아래           19
    ///   북위 55~30 에서 서경 65~동경 45     15   그 밖은 13
    ///   북위 30 아래에서 서경 65~동경 30    25
    ///   북위 20 위                        13
    ///   동경 21~130                       13   그 밖은 24
    /// </code>
    /// <b>바뀌는 것은 지금 곡이 끝난 뒤다</b> — 원본도 이 갈래에서만
    /// <c>CDAudioNextPlayTrack</c>(기다렸다 바꾸기)을 쓴다. 그래서 경계를 넘고도 한동안
    /// 옛 곡이 이어져, 듣는 쪽에서는 경계가 더 북쪽인 것처럼 느껴진다.
    /// </remarks>
    public static int SeaTrackAt(double cellX, double cellY)
    {
        // 원본이 쓰는 값 그대로 견준다(칸 x 16).
        int x = (int)(cellX * PositionScale);
        int y = (int)(cellY * PositionScale);

        if (y < 3888 || y >= 16112) return 19;          // 북위 55 위 · 남위 55 아래

        if (y < 6666)                                    // 북위 55 ~ 30
            return x >= 12778 && x < 25000 ? SeaTrack : 13;

        if (x >= 12778 && x < 23330) return 25;          // 북위 30 아래, 서경 65~동경 30
        if (y < 7777) return 13;                         // 북위 20 위
        return x >= 22330 && x < 34430 ? 13 : 24;        // 동경 21~130
    }

    /// <summary>배 자리를 담아 두는 값이 칸 좌표의 몇 곱인지.</summary>
    private const int PositionScale = 16;

    /// <summary>
    /// 게임 소리 번호를 CD 트랙 번호로 옮기는 값.
    /// </summary>
    /// <remarks>
    /// 원본은 안에서 <b>소리 번호</b>로 부르고 <c>koeicda.dll</c> 에는 CD 트랙으로 넘긴다.
    /// 둘의 차이가 늘 2 다 — 알고 있던 곡 여섯으로 맞대어 확인했다.
    /// <code>
    ///   소리 8  -> 트랙 10  도시(이베리아)     소리 20 -> 트랙 22  술집
    ///   소리 7  -> 트랙  9  도시(북유럽)       소리 21 -> 트랙 23  타이틀
    ///   소리 5  -> 트랙  7  도시(중근동)       소리 24 -> 트랙 26  상륙
    /// </code>
    /// </remarks>
    private const int SoundToTrack = 2;

    /// <summary>
    /// 문화권별 도시 곡. 색인이 문화권 번호(<see cref="CityExeTable.CultureOf"/>)다.
    /// </summary>
    /// <remarks>
    /// 게임 EXE 의 표 <c>0x0056A078</c>(8바이트 x 11 — 소리 번호와 이름)를 그대로 옮겼다.
    /// 그 표를 쓰는 자리는 <c>0x004929E7</c> 이다 — <c>mov edx, [ecx*8 + 0x0056A078]</c> 로
    /// 도시 레코드 <c>+0x58</c>(문화권)을 색인 삼아 소리 번호를 꺼낸다.
    ///
    /// 여기에는 <b>트랙 번호</b>로 옮겨 적었다(소리 번호 + 2).
    /// </remarks>
    private static readonly int[] CityTrackByCulture =
    [
        10,  //  0 이베리아
         9,  //  1 북유럽
         5,  //  2 지중해
         2,  //  3 아프리카
         7,  //  4 중근동(이슬람)
        12,  //  5 인도
         6,  //  6 중국
        27,  //  7 중앙아시아
        27,  //  8 동남아시아
        18,  //  9 일본
         4,  // 10 아메리카
         6,  // 11 동아시아 — 중국(6)을 베껴 둔 칸(CityCultureEdits.CopiedFrom)
    ];

    /// <summary>문화권 번호로 도시 곡을 고른다. 모르는 번호면 기본 도시 곡.</summary>
    public static int CityTrackForCulture(int culture) =>
        culture >= 0 && culture < CityTrackByCulture.Length ? CityTrackByCulture[culture] : CityTrack;

    /// <summary>
    /// 그 도시에서 돌 곡. 문화권마다 다르다 — 세우타처럼 중근동에 드는 도시는 딴 곡이 돈다.
    /// </summary>
    /// <remarks>
    /// 이름으로 받는 길이다. 자료에 적힌 이름은 "이슬람" 인데 원본에서 부르는 말은
    /// "중근동" 이다 — 둘 다 받는다. 번호를 알면 <see cref="CityTrackForCulture"/> 가 낫다.
    /// </remarks>
    public static int CityTrackFor(string? culturalSphere) => CityTrackFor(culturalSphere, -1);

    /// <summary>
    /// 이름으로 고르되, <b>표에 없는 이름</b>(「발칸」 따위)이거나 이름이 비었으면 EXE 문화권 번호로 고른다.
    /// </summary>
    /// <remarks>
    /// 원본은 이름을 안 보고 도시 레코드 <c>+0x58</c> 의 번호만 본다(<c>0x004929E7</c>). 앱 도시 자료에는
    /// 칸디아가 「발칸」으로 적혀 있어 이름으로만 고르면 기본 곡(이베리아, 10)이 났다 — 원본은 지중해(5)다.
    /// </remarks>
    public static int CityTrackFor(string? culturalSphere, int exeCulture) => culturalSphere switch
    {
        "이베리아" => CityTrackByCulture[0],
        "북유럽" => CityTrackByCulture[1],
        "지중해" => CityTrackByCulture[2],
        "아프리카" => CityTrackByCulture[3],
        "이슬람" or "중근동" => CityTrackByCulture[4],
        "인도" => CityTrackByCulture[5],
        "중국" => CityTrackByCulture[6],
        "중앙아시아" => CityTrackByCulture[7],
        "동남아시아" => CityTrackByCulture[8],
        "일본" => CityTrackByCulture[9],
        "아메리카" => CityTrackByCulture[10],
        "동아시아" => CityTrackByCulture[11],
        _ => CityTrackForCulture(exeCulture),
    };

    /// <summary>
    /// 후원자를 알현하는 동안 도는 곡. 집사가 문간에서 돌려보내면 바뀌지 않는다 —
    /// 인사를 받고 안으로 들어갈 때부터다. 그 자리를 나오면 도시 곡으로 돌아간다.
    /// </summary>
    public const int SponsorTrack = 21;

    /// <summary>
    /// 원본에서 실제로 도는 곡 번호를 사람이 읽을 이름과 함께 늘어놓은 것 — BGM 갈아 끼우기
    /// 창(<see cref="Views.CustomBgmDialog"/>)이 목록을 그릴 때 쓴다. 원본에 없는 자리다.
    /// </summary>
    public static readonly (int Track, string Label)[] KnownTracks =
    [
        (TitleTrack, "타이틀"),
        (SeaTrack, "해상 — 유럽 근해(북위 55~30, 서경 65~동경 45)"),
        (13, "해상 — 그 밖 중위도"),
        (19, "해상 — 남·북위 55 밖"),
        (24, "해상 — 동경 21~130 밖"),
        (25, "해상 — 북위 30 아래(서경 65~동경 30)"),
        (CityTrack, "도시 — 이베리아"),
        (9, "도시 — 북유럽"),
        (5, "도시 — 지중해"),
        (2, "도시 — 아프리카"),
        (7, "도시 — 중근동(이슬람)"),
        (12, "도시 — 인도"),
        (6, "도시 — 중국"),
        (27, "도시 — 중앙아시아 · 동남아시아"),
        (18, "도시 — 일본"),
        (4, "도시 — 아메리카"),
        (LandTrack, "뭍 이동"),
        (BattleTrack, "전투(해전·육상전)"),
        (GameOverTrack, "게임 오버"),
        (TavernTrack, "술집"),
        (LoveTrack, "여급 청혼 · 혼인"),
        (DuelTrack, "일기토 · 반란"),
        (ChurchTrack, "교회"),
        (PalaceTrack, "왕궁(유럽 문화권)"),
        (SponsorTrack, "후원자 알현(보고 · 설득 · 계약중단)"),
        // 버그 리포트 #58 — 커스텀 BGM 목록에 빠져 있던 둘. 14 는 은퇴(HomeMenu.RetireTrack, 원본 0x0046216C 소리 0x0C),
        // 17 은 아틀란티스 발견 대본(DISEV 파트 92 의 0E 03 0F)이 튼다. 29 는 원본 · 앱 어디서도 안 틀어 넣지 않는다.
        (14, "은퇴"),
        (17, "아틀란티스 발견"),
    ];

    private readonly MediaVoice _player = new();
    private string _dir = "";
    private int _track = -1;

    /// <summary>마지막으로 만든 곡 틀개 — BGM 등록 창이 미리 듣는 동안 게임 곡을 멈추고 잇는 데 쓴다.</summary>
    public static BgmPlayer? Current { get; private set; }

    /// <summary>마지막으로 알려 준 게임 폴더 — 원곡 자리를 찾는 데 쓴다(<see cref="OriginalPath"/>).</summary>
    private static string _lastDir = "";

    /// <summary>
    /// 그 번호의 <b>원곡</b> 파일 — 게임 폴더 <c>bgm\TrackNN.mp3</c>, 없으면 받아 둔 것. 둘 다 없으면 null.
    /// 갈아 끼운 곡은 안 본다.
    /// </summary>
    public static string? OriginalPath(int track)
    {
        string path = Path.Combine(_lastDir, "bgm", $"Track{track:D2}.mp3");
        if (_lastDir.Length > 0 && File.Exists(path)) return path;
        return BgmAssetDownloader.Existing(track);
    }

    public BgmPlayer()
    {
        Current = this;
        SoundDiagnostics.Watch();   // 장치 음량이 바뀌면 자취를 남긴다(버그 리포트 #45)
        // 지난번에 맞춰 둔 소리 크기로 시작한다.
        Volume = Settings.GameSettings.BgmVolume / (double)Settings.GameSettings.MaxVolume;

        // 못 틀었으면(장치 · 코덱 · 파일) 까닭을 남기고 「안 돌고 있음」으로 돌린다 — 다음 Play 나 창이 앞으로 올 때
        // (Follow) 다시 연다. 예전에는 이 알림을 아무도 안 들어 LastError 가 빈 채 조용했다(버그 리포트 #38).
        _player.Failed += why =>
        {
            LastError = $"Track{_track:D2} — {why}";
            _track = -1;
            _failed = true;
        };

        _player.MediaEnded += (_, _) =>
        {
            // 기다리라고 해 둔 곡이 있으면 이제 갈아탄다(해상에서 해역이 바뀔 때다).
            if (_queued >= 0)
            {
                int next = _queued;
                _queued = -1;
                Play(next);
                return;
            }

            // 없으면 처음으로 되감아 다시 튼다. 이어 재생은 이 한 줄이면 된다.
            _player.Rewind();
            _player.Play();
        };

        // 끝나기 조금 앞에서 미리 되감는다 — 끝남 알림을 받고 다시 틀면 그사이 잠깐 조용해, 짧은 곡(인도 도시 곡 102초)이
        // 돌 때마다 끊긴 듯하다 다시 나왔다(버그 리포트 #122). 끝남 알림은 이 감시가 놓쳤을 때의 뒷길로 남긴다.
        _loopWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _loopWatch.Tick += (_, _) => LoopEarly();
        _loopWatch.Start();
    }

    /// <summary>곡 끝을 지켜보는 시계 — <see cref="LoopEarly"/>.</summary>
    private readonly System.Windows.Threading.DispatcherTimer _loopWatch;

    /// <summary>끝에서 이만큼 남으면 미리 되감는다 — 시계 한 칸(40ms)보다 넉넉히.</summary>
    private static readonly TimeSpan LoopLead = TimeSpan.FromMilliseconds(90);

    /// <summary>
    /// 곡이 끝 <see cref="LoopLead"/> 앞까지 왔으면 처음으로 되감는다(기다리던 곡이 있으면 갈아탄다).
    /// 멈춘 척(<see cref="Pause"/>) · 숨죽임 동안에도 곡은 흐르므로 똑같이 돈다.
    /// </summary>
    private void LoopEarly()
    {
        if (_track < 0 || !_enabled || _player.Duration is not { } length || length < TimeSpan.FromSeconds(2)) return;
        if (_player.Position < length - LoopLead) return;

        if (_queued >= 0)
        {
            int next = _queued;
            _queued = -1;
            Play(next);
            return;
        }
        _player.Rewind();
    }

    /// <summary>지금 곡이 끝나면 갈아탈 곡. 없으면 -1.</summary>
    private int _queued = -1;

    /// <summary>지금 곡이 끝나면 갈아탈 곡. 기다리는 것이 없으면 -1.</summary>
    public int Queued => _queued;

    /// <summary>못 튼 까닭 한 줄. 잘 돌고 있으면 빈 문자열.</summary>
    public string LastError { get; private set; } = "";

    /// <summary>마지막으로 연 파일 — 버그 리포트에 어느 자리(게임 폴더 · 받은 것 · 갈아 끼운 것)인지만 싣는다.</summary>
    public string Source { get; private set; } = "";

    /// <summary>
    /// 버그 리포트에 싣는 지금 상태 한 줄 — 켬 · 곡 · 자리 · 크기 · 뒤에 있음.
    /// </summary>
    public string Describe()
    {
        string where = Source.Length == 0 ? "-"
            : Source.StartsWith(BgmAssetDownloader.CacheDirectory, StringComparison.OrdinalIgnoreCase) ? "받은 곡"
            : _dir.Length > 0 && Source.StartsWith(_dir, StringComparison.OrdinalIgnoreCase) ? "게임 폴더"
            : Source.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) ? "실행 폴더"
            : "갈아 끼운 곡";
        string length = _player.Duration is { } d ? $"{d.TotalSeconds:0}s" : "?";
        return $"{(_enabled ? "켬" : "끔")} · 곡 {_track} (원함 {_wanted}) · {where} · {_player.State} {_player.Position.TotalSeconds:0.0}/{length}"
               + $" · 크기 {_volume:0.00} → {Heard:0.00}{(_away ? " · 뒤에 있음" : "")}{(_hushed ? " · 숨죽임" : "")}{(_paused ? " · 멈춘 척" : "")}";
    }

    /// <summary>게임 창이 뒤에 있다고 보는지 — 「백그라운드 음소거」가 이것을 따른다.</summary>
    public static bool Away => _away;

    /// <summary>지금 도는 곡 번호. 아무것도 안 틀고 있으면 -1.</summary>
    public int Track => _track;

    /// <summary>게임 폴더를 알려 준다. 그 밑의 <c>bgm</c> 을 본다.</summary>
    public void SetGameDirectory(string gameDir) => _dir = _lastDir = gameDir;

    /// <summary>게임 폴더에 BGM이 준비되어 있는지 확인한다.</summary>
    public static bool IsAvailable(string gameDir) =>
        File.Exists(Path.Combine(gameDir, "bgm", $"Track{RequiredTrack:D2}.mp3"))
        || BgmAssetDownloader.Existing(RequiredTrack) != null;

    /// <summary>곡을 틀지. 끄면 소리를 멈추고, 켜면 마지막으로 틀라던 곡부터 다시 돈다.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (!value) { Stop(); return; }
            int again = _wanted;
            _wanted = -1;
            if (again >= 0) Play(again);
        }
    }

    private bool _enabled = true;

    /// <summary>마지막으로 틀라고 한 곡. 껐다 켤 때 이 곡으로 돌아온다.</summary>
    private int _wanted = -1;

    /// <summary>
    /// 지금 곡을 끝까지 들려 준 뒤에 갈아탄다. <b>해상에서 해역이 바뀔 때</b> 쓴다 —
    /// 원본은 그때만 곡을 자르지 않고 기다린다.
    /// </summary>
    /// <remarks>
    /// 도시에 들어가거나 건물에 들어설 때는 이것이 아니라 <see cref="Play"/> 다.
    /// 그쪽은 곡을 그 자리에서 자른다 — 원본도 그렇다.
    ///
    /// 아무것도 안 돌고 있으면 기다릴 것이 없으므로 바로 튼다.
    /// </remarks>
    public void PlayWhenDone(int track)
    {
        if (_track == track) { _queued = -1; return; }
        if (_track < 0 || !_enabled) { Play(track); return; }
        _queued = track;
    }

    /// <summary>그 번호의 곡으로 갈아 튼다. 이미 그 곡이 돌고 있으면 그대로 둔다.</summary>
    public void Play(int track)
    {
        _queued = -1;   // 바로 갈아타라고 했으니 기다리던 것은 버린다
        if (_wanted == track && _track == track) return;
        _wanted = track;
        if (!_enabled) return;
        if (_track == track) return;

        // 등록해 둔 갈아 끼우기가 있으면 그것을 먼저 본다 — 원본에 없는 기능이라 꺼 두면
        // 안 본다(모드 창의 "커스텀 BGM"). 파일이 지워졌으면 조용히 원래 곡으로 물러난다.
        string? custom = Settings.GameSettings.CustomBgmEnabled
            ? Settings.GameSettings.CustomBgmTrackPath(track)
            : null;
        string path = custom != null && File.Exists(custom)
            ? custom
            : Path.Combine(_dir, "bgm", $"Track{track:D2}.mp3");
        if (!File.Exists(path))
            path = BgmAssetDownloader.Existing(track) ?? BgmAssetDownloader.CachePath(track);
        if (!File.Exists(path))
        {
            LastError = $"{path} 없음";
            return;
        }

        try
        {
            _track = track;
            _failed = false;
            _paused = false;   // 새 곡을 열었으니 멈춘 자리는 버린다
            LastError = "";
            Source = path;
            _player.Open(new Uri(path));
            _player.Volume = Heard;
            _player.Play();
            SoundDiagnostics.Doing($"곡 {track} 틂");
        }
        catch (Exception ex)
        {
            LastError = $"{path} 를 틀지 못했습니다 — {ex.Message}";
        }
    }

    /// <summary>
    /// 소리 크기(0~1). 설정 창에서 갈면 <b>틀고 있는 곡에 곧바로</b> 먹는다.
    /// </summary>
    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            _player.Volume = Heard;
        }
    }

    private double _volume = 1;

    /// <summary>실제로 내는 크기 — 숨죽이는 중(<see cref="Hush"/> · <see cref="Pause"/>)이거나, 게임 창이 뒤에 있고 「백그라운드 음소거」가 켜져 있으면 0 이다.</summary>
    private double Heard => _hushed || _paused || (_away && Settings.GameSettings.MuteBgmInBackground) ? 0 : _volume;

    /// <summary>곡을 숨죽이고 있는지 — <see cref="Hush"/> 와 <see cref="Unhush"/> 사이.</summary>
    private bool _hushed;

    /// <summary>
    /// 곡을 <b>끊은 것처럼</b> 들리게 한다 — 소리만 0 으로 두고 곡은 그대로 돌린다. <see cref="Unhush"/> 가 처음부터 되튼다.
    /// 폭풍 장면처럼 원본이 곡을 끊었다 끝에 다시 트는 자리(<c>0x00497768</c> · <c>0x004229F0</c>)에 쓴다.
    /// </summary>
    /// <remarks>
    /// 예전에는 <see cref="Stop"/> 으로 곡을 닫았다가 다시 열었다. 효과음까지 꺼 둔 판이면 그동안 이 앱의 소리 흐름이 하나도 없어
    /// 소리 장치가 쉬었다가 다시 깨는데, 그때 <b>장치(Windows) 음량을 100 으로 되돌리는 USB 소리 장치</b>가 있는 것으로 본다
    /// (버그 리포트 #45 — Sound Blaster X4, 장치 음량 5 → 폭풍이 지나가면 100. 앱 코드는 장치 음량을 읽기만 하고, 다른 장치에서는
    /// 같은 차례로 돌려도 장치 음량이 그대로였다). 흐름을 끊지 않으면 장치는 쉬지 않는다.
    /// </remarks>
    public void Hush()
    {
        _hushed = true;
        _player.Volume = Heard;
        SoundDiagnostics.Doing("곡 숨죽임");
    }

    /// <summary>숨죽인 곡을 처음으로 되감아 제 크기로 되튼다.</summary>
    public void Unhush()
    {
        if (!_hushed) return;
        _hushed = false;
        if (_track >= 0 && _enabled)
        {
            _player.Rewind();
            _player.Volume = Heard;
            _player.Play();
        }
        else _player.Volume = Heard;
        SoundDiagnostics.Doing($"곡 {_track} 되틂");
    }

    /// <summary>게임이 뒤에 있는지 — 다른 프로그램이 앞에 있거나 게임 창이 접혔다.</summary>
    private static bool _away;

    /// <summary>
    /// 게임 창이 앞에 있는지를 따른다 — 다른 프로그램으로 넘어가거나 창을 접으면 「백그라운드 음소거」대로 곡 소리를 죽인다.
    /// 곡은 멈추지 않고 소리만 죽인다 — 해전 승패 소리 동안의 <see cref="Pause"/> 와 엉키지 않게.
    /// </summary>
    /// <remarks>
    /// 접기는 따로 본다 — 작업표시줄이나 _ 단추로 접으면 접힌 창이 활성으로 남아 앱의 <c>Deactivated</c> 가 안 온다
    /// (도시 화면 쪽지들의 OverlayNotes 와 같다).
    /// </remarks>
    public static void Follow(System.Windows.Window main)
    {
        bool front = true;
        void Sync()
        {
            _away = !front || main.WindowState == System.Windows.WindowState.Minimized;
            Refresh();
        }
        if (System.Windows.Application.Current is { } app)
        {
            app.Activated += (_, _) => { front = true; Sync(); Current?.Retry(); };
            app.Deactivated += (_, _) => { front = false; Sync(); };
        }
        main.StateChanged += (_, _) => Sync();
        Sync();
    }

    /// <summary>
    /// 틀어야 할 곡이 있는데 못 틀고 있으면 다시 연다 — 소리 장치가 잠시 막혔다 풀렸을 때(다른 프로그램 · 장치 바뀜) 창을
    /// 다시 앞으로 가져오면 돌아오게.
    /// </summary>
    /// <summary>틀다가 못 틀었다 — 일부러 멈춘 것(<see cref="Stop"/>)과 갈라, 이때만 <see cref="Retry"/> 가 다시 연다.</summary>
    private bool _failed;

    private void Retry()
    {
        if (!_failed || !_enabled || _track >= 0 || _wanted < 0) return;
        int again = _wanted;
        _wanted = -1;
        Play(again);
    }

    /// <summary>「백그라운드 음소거」를 바꿨거나 앞뒤가 바뀌었다 — 지금 크기를 다시 먹인다.</summary>
    public static void Refresh()
    {
        if (Current is { } bgm) bgm._player.Volume = bgm.Heard;
    }

    /// <summary>
    /// 곡을 그 자리에서 멈춘다 — <see cref="Resume"/> 이 멈춘 자리부터 잇는다. 원본의 CDAudioPause
    /// (<c>0x00422B50</c> → koeicda.dll)다. 해전이 끝나 승패 소리를 낼 동안 쓴다.
    /// </summary>
    /// <remarks>
    /// 정말로 멈추지 않는다 — 소리만 0 으로 두고 곡은 흘려 두었다가, <see cref="Resume"/> 이 멈춘 자리로 되돌려 제 크기로 잇는다.
    /// 효과음까지 꺼 둔 판에서 흐름이 끊기면 소리 장치가 쉬었다 깨며 Windows 음량을 100 으로 올리는 장치가 있다(버그 리포트 #45 · #46 · #47).
    /// </remarks>
    public void Pause()
    {
        if (_track < 0 || _paused) return;
        _pausedAt = _player.Position;
        _paused = true;
        _player.Volume = Heard;
        SoundDiagnostics.Doing("곡 멈춘 척");
    }

    /// <summary>멈춘 곡을 잇는다 — 원본의 CDAudioResume(<c>0x00422B90</c>).</summary>
    public void Resume()
    {
        if (!_paused) return;
        _paused = false;
        if (_track >= 0 && _enabled)
        {
            _player.Seek(_pausedAt);
            _player.Volume = Heard;
            _player.Play();
        }
        else _player.Volume = Heard;
        SoundDiagnostics.Doing($"곡 {_track} 이음");
    }

    /// <summary><see cref="Pause"/> 와 <see cref="Resume"/> 사이 — 소리만 죽이고 흘려 둔다.</summary>
    private bool _paused;

    /// <summary><see cref="Pause"/> 한 자리 — <see cref="Resume"/> 이 여기로 되돌린다.</summary>
    private TimeSpan _pausedAt;

    public void Stop()
    {
        _player.Stop();
        _player.Close();
        _track = -1;
        _failed = false;
        _hushed = false;
        _paused = false;
        SoundDiagnostics.Doing("곡 멈춤");
    }

    public void Dispose() => Stop();
}

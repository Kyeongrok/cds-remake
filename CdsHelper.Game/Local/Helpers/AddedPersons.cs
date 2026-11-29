using System.Text.Json.Serialization;
using CdsHelper.Game.Engine.Table;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// 원본 281명(+ 누적 캐릭터 자리) 뒤에 <b>더해 넣은 인물</b> — 원본에 없는 사람이다(황형 · 미요시 유키나가, 요청).
/// </summary>
/// <remarks>
/// <c>exe-tables/persons-added.json</c>(표 이름 「인물-더한것」)에 인물 줄과 밑줄(나라 · 직업 · 얼굴 · 혈액형)을 함께 적는다.
/// 번호는 누적 캐릭터 자리 끝(<see cref="Engine.AccData.FirstPerson"/> + <see cref="Engine.AccData.Slots"/>, 곧 286)부터 차례로 붙는다 —
/// 세이브는 인물 줄을 안 적고 불러올 때마다 세상을 새로 짓으므로(<see cref="PersonWorld"/>) 번호가 늘 같으면 된다.
/// 고용한 부하는 세이브가 이름으로 찾으니, 한 번 낸 사람의 이름은 바꾸지 않는다.
/// </remarks>
public static class AddedPersons
{
    /// <summary>표 이름.</summary>
    private const string CacheName = "인물-더한것";

    /// <summary>더한 사람 한 줄 — 인물 표 칸에 밑표 칸(Nation · Job · JobName · Blood)을 더한 꼴이다.</summary>
    public sealed record Entry
    {
        public string First { get; init; } = "";
        public string Last { get; init; } = "";
        public int Grade { get; init; } = 2;
        public int Fame { get; init; }
        public int City { get; init; } = -1;
        public int Building { get; init; } = -1;
        public int Age { get; init; }
        public int Hire { get; init; } = 2;
        public int Kind { get; init; }
        public int Appear { get; init; } = 1;
        public int Fee { get; init; }
        public int Face { get; init; }
        /// <summary>술집에 서는 제 전신 그림 번호(<c>asset/guest/guest-번호.png</c>). −1 이면 문화권 손님 그림에서 고른다.</summary>
        public int Body { get; init; } = -1;
        public bool Female { get; init; }
        public int[] Stats { get; init; } = new int[6];
        public int[] Skills { get; init; } = new int[13];
        public int[] Languages { get; init; } = new int[14];
        public int Nation { get; init; }
        public int Job { get; init; }
        public string JobName { get; init; } = "";
        public int Blood { get; init; }
    }

    internal sealed record Snapshot(List<Entry> People);

    private static List<Entry>? _all;

    static AddedPersons() => TableCache.Reloaded += () => _all = null;

    /// <summary>더한 사람 전부(표에 적힌 차례).</summary>
    public static IReadOnlyList<Entry> All => _all ??= TableCache.Read<Snapshot>(CacheName)?.Data.People ?? [];

    /// <summary>더한 사람의 첫 번호.</summary>
    public static int FirstId => Engine.AccData.FirstPerson + Engine.AccData.Slots;

    /// <summary>그 번호가 더한 사람이면 그 줄. 아니면 null.</summary>
    public static Entry? Find(int id) => id >= FirstId && id - FirstId < All.Count ? All[id - FirstId] : null;

    /// <summary>세상에 앉힐 인물 줄을 새로 짓는다 — 세상이 줄을 고쳐 쓰므로 지을 때마다 새것이다.</summary>
    public static PersonTable.Row RowOf(Entry e, int id) => new()
    {
        Id = id,
        First = e.First,
        Last = e.Last,
        Grade = e.Grade,
        Fame = e.Fame,
        City = e.City,
        Building = e.Building,
        Age = e.Age,
        Hire = e.Hire,
        Kind = e.Kind,
        Appear = e.Appear,
        Fee = e.Fee,
        Face = e.Face,
        Female = e.Female,
        Stats = [.. e.Stats],
        Skills = [.. e.Skills],
        Languages = [.. e.Languages],
    };

    /// <summary>그 사람의 밑줄(나라 · 직업 · 얼굴 · 혈액형).</summary>
    public static PersonTemplate.Template TemplateOf(Entry e, int id) =>
        new(id, e.Nation, e.Job, e.Face, e.Blood, e.JobName, e.Female);
}

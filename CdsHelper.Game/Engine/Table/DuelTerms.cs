using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// 커스텀 발견물 · 추가 퀘스트의 「[일기토]」 줄 — 「우르그·백 무대 갑판」. 앞은 인물 이름(가운뎃점은 빼도 된다)이나 번호이고,
/// 무대는 빼도 된다(초원).
/// </summary>
/// <remarks>
/// 원본 아부심벨 대신전(파트 31)이 <c>26 0F 3</c>(무대 모래) 뒤에 <c>0C 0D 207</c> 로 싸우는 것과 같다. 상대의 몸짓 그림은 무대가
/// 아니라 그 인물 나라의 수도 문화권으로 게임이 고른다(<see cref="Engine.Game.DuelSetOf"/>).
/// </remarks>
public static class DuelTerms
{
    /// <summary>무대 이름(<see cref="DuelArt.ForStage"/> 의 0~6).</summary>
    public static readonly string[] Stages = ["갑판", "초원", "숲", "모래", "술집", "모스크", "사원"];

    /// <param name="Person">상대 인물 번호.</param>
    /// <param name="Stage">무대 0~6. 안 정했으면 −1.</param>
    /// <param name="Error">어긋난 까닭. 맞으면 null.</param>
    public readonly record struct Terms(int Person, int Stage, string? Error);

    /// <summary>줄의 글(「[일기토]」 뒤)을 푼다.</summary>
    public static Terms Parse(string text)
    {
        var m = Regex.Match(text.Trim(), @"^(?<who>.+?)(?:\s+무대\s+(?<stage>\S+))?$");
        if (!m.Success) return new(-1, -1, "상대 인물을 적어 주세요");
        string who = m.Groups["who"].Value.Trim(), where = m.Groups["stage"].Value;
        int person = SeaTerms.PersonOf(who);
        if (person < 0) return new(-1, -1, $"「{who}」 — 그런 인물이 없습니다");
        if (SeaTerms.IsMonster(person)) return new(-1, -1, "바다 괴물과는 일기토를 할 수 없습니다");
        if (where.Length == 0) return new(person, -1, null);
        int stage = int.TryParse(where, out int n) ? n : Array.IndexOf(Stages, where);
        return stage >= 0 && stage < Stages.Length
            ? new(person, stage, null)
            : new(-1, -1, $"무대 「{where}」 — 그런 무대가 없습니다({string.Join(" · ", Stages)})");
    }

    /// <summary>줄의 글을 짓는다.</summary>
    public static string Write(string who, int stage) => stage >= 0 ? $"{who} 무대 {Stages[stage]}" : who;

    /// <summary>대본 명령으로 굽는다 — 이겼는지는 「마지막 결과」에 남는다.</summary>
    public static IEnumerable<JsonObject> Bake(string text)
    {
        var t = Parse(text);
        if (t.Stage >= 0)
            yield return new JsonObject { ["OpCode"] = "26 0F", ["Call"] = "SetDuelSet", ["Args"] = new JsonObject { ["Set"] = t.Stage } };
        yield return new JsonObject { ["OpCode"] = "0C 0D", ["Call"] = "Duel", ["Args"] = new JsonObject { ["Person"] = Math.Max(0, t.Person) } };
    }
}

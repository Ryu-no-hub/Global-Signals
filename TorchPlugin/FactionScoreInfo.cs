using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

public class FactionScoreInfo
{
    public long FactionId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public string Name { get; set; }
    public string Tag { get; set; }
    public int Score { get; set; }
    public int Power { get; set; }
    public float TerritoryControl { get; set; }
    public int Activity { get; set; }
    public double Hours2W { get; set; }
    public List<string> CapturedPlanets { get; set; } = new List<string>();
    public List<FactionScoreHistoryEntry> ScoreHistory { get; set; } = new List<FactionScoreHistoryEntry>();

    internal FactionScoreInfo CopyForScoring()
    {
        var copy = (FactionScoreInfo)MemberwiseClone();
        copy.ScoreHistory = ScoreHistory == null
            ? new List<FactionScoreHistoryEntry>()
            : new List<FactionScoreHistoryEntry>(ScoreHistory);
        return copy;
    }
}

public class FactionScoreHistoryEntry
{
    public DateTime TimestampUtc { get; set; }
    public int Score { get; set; }
}

public sealed class FactionScoreReport
{
    public DateTime CompletedUtc { get; set; }
    public string ConquestStatus { get; set; }
    public List<FactionScoreReportRow> Rows { get; set; } = new List<FactionScoreReportRow>();

    internal StringBuilder AppendTo(StringBuilder output, bool showAll)
    {
        output.AppendLine("----- Faction Scores -----");
        if (CompletedUtc != DateTime.MinValue)
            output.AppendLine($"Last scored: {CompletedUtc:yyyy-MM-dd HH:mm:ss} UTC.");
        if (!string.IsNullOrEmpty(ConquestStatus))
            output.Append(ConquestStatus);

        int count = 0;
        foreach (var row in Rows.Where(row => row.Score != 0 && (showAll || row.IsActive))
            .OrderByDescending(row => row.Score))
        {
            output.AppendLine(row.Text);
            output.AppendLine();
            count++;
        }

        return output.Append("Factions: ").Append(count);
    }
}

public sealed class FactionScoreReportRow
{
    public int Score { get; set; }
    public bool IsActive { get; set; }
    public string Text { get; set; }
}

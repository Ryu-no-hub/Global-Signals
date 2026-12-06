using System;
using System.Collections.Generic;
using System.Globalization;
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

        int count = 0;
        foreach (var row in Rows.Where(row => row.Score != 0 && (showAll || row.IsActive))
            .OrderByDescending(row => row.Score))
        {
            output.AppendLine(row.Text);
            output.AppendLine();
            count++;
        }

        output.Append("Factions: ").Append(count);
        if (!string.IsNullOrWhiteSpace(ConquestStatus))
        {
            const string legacyPrefix = "Planetary Conquest ";
            var status = ConquestStatus.TrimEnd('\r', '\n');
            if (status.StartsWith(legacyPrefix, StringComparison.Ordinal))
                status = "Game " + status.Substring(legacyPrefix.Length);

            const string legacyCountdown = "Game countdown ends at ";
            if (CompletedUtc != DateTime.MinValue && status.StartsWith(legacyCountdown, StringComparison.Ordinal) &&
                DateTime.TryParseExact(status.Substring(legacyCountdown.Length), "yyyy-MM-dd HH:mm:ss 'UTC.'",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var deadline))
                status = FormatCountdown(deadline, CompletedUtc);

            output.AppendLine().Append(status);
        }

        return output;
    }

    internal static string FormatCountdown(DateTime deadlineUtc, DateTime scoredAtUtc, string projectedWinner = null)
    {
        var hoursLeft = Math.Max(0, (deadlineUtc - scoredAtUtc).TotalHours);
        var countdown = $"Game countdown ends in {hoursLeft:0.0} hours.";
        return projectedWinner == null ? countdown : $"{countdown} {projectedWinner} will win if they remain the sole faction with a captured planet and no planet becomes contested.";
    }
}

public sealed class FactionScoreReportRow
{
    public int Score { get; set; }
    public bool IsActive { get; set; }
    public string Text { get; set; }
}

using System.Text.Json;

namespace LogAnalyzer;

public record RunInfo(long Id, string Started, string? Finished, long SessionId, string Session,
    string? Profile, string Path, string Status, string? Error, long? Total, long? Findings);
public record RunDetails(RunInfo Run, AnalysisProfile Settings, AnalysisResult? Result);

public sealed partial class Workspace
{
    public AnalysisResult Analyze(long id, string output, string? name = null, AnalysisProfile? custom = null)
    {
        var draft = Get(id);
        var profile = custom ?? (name == null ? AnalysisProfile.Default : LoadProfile(name));
        var started = DateTimeOffset.UtcNow;
        string path = Path.GetFullPath(output);
        AnalysisProfile ResolvePeriod(AnalysisProfile value) => value with
        {
            Filter = value.Filter with { From = value.Filter.From ?? draft.From, To = value.Filter.To ?? draft.To }
        };
        profile = ResolvePeriod(profile);
        if (custom != null && name != null)
        {
            if (!FilterNames().Contains(name, StringComparer.OrdinalIgnoreCase)) name = null;
            else if (ResolvePeriod(LoadProfile(name)) != profile) name += " (изменён)";
        }
        using var start = Command("""
            INSERT INTO analysis_run(started_utc,draft_id,draft_name,profile_name,settings,report_path,status)
            SELECT $0,$1,$2,$3,$4,$5,'RUNNING' FROM draft WHERE id=$1 AND archived_utc IS NULL RETURNING id
            """, started.ToString("O"), id, draft.Name, (object?)name ?? DBNull.Value,
            JsonSerializer.Serialize(profile), path);
        if (start.ExecuteScalar() is not long run) throw new ArgumentException("Сеанс больше не активен.");
        try
        {
            var result = Track(id, "Анализ", () =>
            {
                profile.Validate();
                var selection = profile.Filter.Apply(this, id);
                var session = new AnalysisSession(id, started, selection.From, selection.To);
                return Report.Analyze(new DataSource(1, session, "DRAFT", draft.Name),
                    selection.Rows, path, options: profile.Detection);
            });
            Execute("UPDATE analysis_run SET finished_utc=$0,status='DONE',result=$1 WHERE id=$2",
                DateTimeOffset.UtcNow.ToString("O"), JsonSerializer.Serialize(result), run);
            return result;
        }
        catch (Exception ex)
        {
            Execute("UPDATE analysis_run SET finished_utc=$0,status='FAILED',error=$1 WHERE id=$2",
                DateTimeOffset.UtcNow.ToString("O"), ex.Message, run);
            throw;
        }
    }

    public List<RunInfo> Runs(long? id = null)
    {
        using var cmd = Command("""
            SELECT id,started_utc,finished_utc,draft_id,draft_name,profile_name,report_path,status,error,
                   json_extract(result,'$.Total'),json_array_length(result,'$.Findings')
            FROM analysis_run WHERE $0 IS NULL OR id=$0 ORDER BY id DESC
            """, (object?)id ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<RunInfo>();
        string? Text(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        while (r.Read())
            list.Add(new(r.GetInt64(0), r.GetString(1), Text(2), r.GetInt64(3), r.GetString(4),
                Text(5), r.GetString(6), r.GetString(7), Text(8),
                r.IsDBNull(9) ? null : r.GetInt64(9), r.IsDBNull(10) ? null : r.GetInt64(10)));
        return list;
    }

    public RunDetails Details(long id)
    {
        var info = Runs(id).SingleOrDefault() ?? throw new KeyNotFoundException("Запуск не найден.");
        using var cmd = Command("SELECT settings,result FROM analysis_run WHERE id=$0", id);
        using var r = cmd.ExecuteReader();
        r.Read();
        return new(info, JsonSerializer.Deserialize<AnalysisProfile>(r.GetString(0))!,
            r.IsDBNull(1) ? null : JsonSerializer.Deserialize<AnalysisResult>(r.GetString(1)));
    }
}

using System.Text;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Survey;

namespace Survey1521.Endpoints;

/// <summary>
/// CSV exports for the manager. Semicolon-separated UTF-8 with BOM, so Excel with Greek regional settings
/// opens them directly; SPSS reads them with "Delimiter: semicolon".
/// </summary>
public static class Exports
{
    const char Sep = ';';

    public static void MapExports(this WebApplication app)
    {
        app.MapGet("/export/data.csv", ExportDataAsync).RequireAuthorization("Manager");
        app.MapGet("/export/codebook.csv", ExportCodebook).RequireAuthorization("Manager");
        app.MapGet("/export/report.csv", ExportReportAsync).RequireAuthorization("Manager");
    }

    /// <summary>
    /// Readable report: one row per interview, one column per question (grid items as Δ1_1 …),
    /// the answer written as its label. Multiple answers are joined with " | ".
    /// </summary>
    static async Task ExportReportAsync(HttpContext http, AppDb db, Clock clock)
    {
        var columns = new List<(string Header, Question Q, int? Item)>();
        foreach (var q in Questionnaire.All)
        {
            if (q.Type == QuestionType.Grid)
                foreach (var i in q.Items!) columns.Add(($"{q.Label}_{i.Code}", q, i.Code));
            else
                columns.Add((q.Label, q, null));
        }
        var labels = Questionnaire.All.ToDictionary(q => q.Variable, q => q.Options.ToDictionary(o => o.Code, o =>
        {
            // Labels like "Όχι → τέλος συνέντευξης" carry an agent instruction; the report shows only the answer.
            var arrow = o.Label.IndexOf('→');
            return arrow > 0 ? o.Label[..arrow].Trim() : o.Label;
        }));

        http.Response.ContentType = "text/csv; charset=utf-8";
        http.Response.Headers.ContentDisposition = $"attachment; filename=\"1521_report_{clock.Now:yyyyMMdd_HHmm}.csv\"";

        await using var writer = new StreamWriter(http.Response.Body, new UTF8Encoding(true));
        await writer.WriteLineAsync(string.Join(Sep,
            new[] { "ID", "ΗΜΕΡΟΜΗΝΙΑ", "ΩΡΑ", "ΣΥΝΕΝΤΕΥΚΤΗΣ", "ΚΑΤΑΣΤΑΣΗ" }.Concat(columns.Select(c => Csv(c.Header)))));

        var agents = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Username);
        // Only calls that reached the questionnaire (partial interviews included); the other call outcomes are on the Dashboard.
        var interviews = await db.Interviews.AsNoTracking()
            .Where(i => i.Status == InterviewStatus.Completed || i.Status == InterviewStatus.ScreenedOut
                        || (i.Status == InterviewStatus.Interrupted && db.Answers.Any(a => a.InterviewId == i.Id)))
            .OrderBy(i => i.Id)
            .Select(i => new { i.Id, i.AgentId, i.SubmittedAt, i.Status }).ToListAsync();

        var answers = db.Answers.AsNoTracking().OrderBy(a => a.InterviewId).ThenBy(a => a.Id)
            .Select(a => new { a.InterviewId, a.Variable, a.Value, a.Text })
            .AsAsyncEnumerable().GetAsyncEnumerator(http.RequestAborted);
        var hasAnswer = await answers.MoveNextAsync();

        string Label(string variable, int? value) =>
            value is int v && labels.TryGetValue(variable, out var map) && map.TryGetValue(v, out var l) ? l : value?.ToString() ?? "";

        var values = new Dictionary<string, List<string>>();
        var otherText = new Dictionary<string, string>();
        foreach (var i in interviews)
        {
            values.Clear();
            otherText.Clear();
            while (hasAnswer && answers.Current.InterviewId < i.Id) hasAnswer = await answers.MoveNextAsync();
            while (hasAnswer && answers.Current.InterviewId == i.Id)
            {
                var a = answers.Current;
                if (a.Variable.EndsWith("_OTH")) otherText[a.Variable[..^4]] = a.Text ?? "";
                else
                {
                    // Grid answers are stored as D1_n; their labels come from the grid question D1.
                    var baseVar = labels.ContainsKey(a.Variable) ? a.Variable : a.Variable[..a.Variable.LastIndexOf('_')];
                    var text = a.Text ?? Label(baseVar, a.Value);
                    if (!values.TryGetValue(a.Variable, out var list)) values[a.Variable] = list = new List<string>();
                    list.Add(text);
                }
                hasAnswer = await answers.MoveNextAsync();
            }

            var sb = new StringBuilder();
            sb.Append(i.Id).Append(Sep)
              .Append(i.SubmittedAt.ToString("dd/MM/yyyy")).Append(Sep)
              .Append(i.SubmittedAt.ToString("HH:mm")).Append(Sep)
              .Append(Csv(agents.GetValueOrDefault(i.AgentId, i.AgentId.ToString()))).Append(Sep)
              .Append(i.Status switch
              {
                  InterviewStatus.Completed => "Ολοκληρωμένη",
                  InterviewStatus.ScreenedOut => "Μη επιλέξιμος",
                  _ => "Ημιτελής",
              });

            foreach (var c in columns)
            {
                sb.Append(Sep);
                var key = c.Item is int item ? c.Q.ItemVariable(item) : c.Q.Variable;
                if (!values.TryGetValue(key, out var list)) continue;
                var cell = string.Join(" | ", list);
                if (otherText.TryGetValue(key, out var oth) && oth.Length > 0) cell += ": " + oth;
                sb.Append(Csv(cell));
            }
            await writer.WriteLineAsync(sb.ToString());
        }
        await answers.DisposeAsync();
    }

    static async Task ExportDataAsync(HttpContext http, AppDb db, Clock clock)
    {
        var columns = Questionnaire.Columns().ToList();
        var multiVars = Questionnaire.All.Where(q => q.Type == QuestionType.Multi).Select(q => q.Variable).ToHashSet();

        http.Response.ContentType = "text/csv; charset=utf-8";
        http.Response.Headers.ContentDisposition = $"attachment; filename=\"1521_survey_{clock.Now:yyyyMMdd_HHmm}.csv\"";

        await using var writer = new StreamWriter(http.Response.Body, new UTF8Encoding(true));
        await writer.WriteLineAsync(string.Join(Sep,
            new[] { "ID", "AGENT", "SUBMITTED_AT", "STATUS" }.Concat(columns.Select(c => c.Column))));

        var agents = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Username);
        // Only calls that reached the questionnaire (partial interviews included); the other call outcomes are on the Dashboard.
        var interviews = await db.Interviews.AsNoTracking()
            .Where(i => i.Status == InterviewStatus.Completed || i.Status == InterviewStatus.ScreenedOut
                        || (i.Status == InterviewStatus.Interrupted && db.Answers.Any(a => a.InterviewId == i.Id)))
            .OrderBy(i => i.Id)
            .Select(i => new { i.Id, i.AgentId, i.SubmittedAt, i.Status }).ToListAsync();

        // Answers are streamed in interview order so the export never holds all of them in memory.
        var answers = db.Answers.AsNoTracking().OrderBy(a => a.InterviewId).ThenBy(a => a.Id)
            .Select(a => new { a.InterviewId, a.Variable, a.Value, a.Text })
            .AsAsyncEnumerable().GetAsyncEnumerator(http.RequestAborted);
        var hasAnswer = await answers.MoveNextAsync();

        var values = new Dictionary<string, string>();
        foreach (var i in interviews)
        {
            values.Clear();
            while (hasAnswer && answers.Current.InterviewId < i.Id) hasAnswer = await answers.MoveNextAsync();
            while (hasAnswer && answers.Current.InterviewId == i.Id)
            {
                var a = answers.Current;
                if (multiVars.Contains(a.Variable))
                {
                    values[$"{a.Variable}_{a.Value}"] = "1";
                    values[a.Variable] = "answered";
                }
                else
                {
                    values[a.Variable] = a.Text ?? a.Value?.ToString() ?? "";
                }
                hasAnswer = await answers.MoveNextAsync();
            }

            var sb = new StringBuilder();
            sb.Append(i.Id).Append(Sep)
              .Append(Csv(agents.GetValueOrDefault(i.AgentId, i.AgentId.ToString()))).Append(Sep)
              .Append(i.SubmittedAt.ToString("yyyy-MM-dd HH:mm:ss")).Append(Sep)
              .Append((int)i.Status);

            foreach (var c in columns)
            {
                sb.Append(Sep);
                if (c.Q.Type == QuestionType.Multi)
                    sb.Append(values.ContainsKey(c.Column) ? "1" : values.ContainsKey(c.Q.Variable) ? "0" : "");
                else if (values.TryGetValue(c.Column, out var v))
                    sb.Append(c.IsText ? Csv(v) : v);
            }
            await writer.WriteLineAsync(sb.ToString());
        }
        await answers.DisposeAsync();
    }

    static IResult ExportCodebook()
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(Sep, "VARIABLE", "QUESTION", "TEXT", "CODE", "LABEL"));
        void Row(string variable, string q, string text, string code, string label) =>
            sb.AppendLine(string.Join(Sep, Csv(variable), Csv(q), Csv(text), Csv(code), Csv(label)));

        Row("ID", "", "Αύξων αριθμός συνέντευξης", "", "");
        Row("AGENT", "", "Όνομα χρήστη συνεντευκτή", "", "");
        Row("SUBMITTED_AT", "", "Ημερομηνία και ώρα υποβολής", "", "");
        Row("STATUS", "", "Κατάσταση", "1", "Ολοκληρωμένη συνέντευξη");
        Row("STATUS", "", "Κατάσταση", "2", "Μη επιλέξιμος (S1 = Όχι)");
        Row("STATUS", "", "Κατάσταση", "4", "Ημιτελής συνέντευξη (διακόπηκε· κρατήθηκαν οι απαντήσεις που δόθηκαν)");

        foreach (var c in Questionnaire.Columns())
        {
            var q = c.Q;
            if (c.IsText)
            {
                Row(c.Column, q.Label, c.Column == q.TextVariable ? $"{q.Text} – Άλλο (κείμενο)" : q.Text, "", "Ελεύθερο κείμενο");
            }
            else if (q.Type == QuestionType.Multi)
            {
                var label = q.Options.First(o => o.Code == c.Code).Label;
                Row(c.Column, q.Label, $"{q.Text} – {label}", "1", "Αναφέρθηκε");
                Row(c.Column, q.Label, $"{q.Text} – {label}", "0", "Δεν αναφέρθηκε");
            }
            else
            {
                var text = q.Type == QuestionType.Grid ? $"{q.Text} – {q.Items!.First(i => i.Code == c.Code).Label}" : q.Text;
                foreach (var o in q.Options) Row(c.Column, q.Label, text, o.Code.ToString(), o.Label);
            }
        }
        sb.AppendLine();
        sb.AppendLine(Csv("Κενό κελί = η ερώτηση δεν αφορούσε τον ερωτώμενο (δρομολόγηση), δεν απαντήθηκε (μόνο για Ε1) ή η συνέντευξη έμεινε ημιτελής (STATUS = 4)."));

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return Results.File(bytes, "text/csv; charset=utf-8", "1521_survey_codebook.csv");
    }

    static string Csv(string value)
    {
        // Text typed by agents could start with = + - @ and be run by Excel as a formula.
        if (value.Length > 0 && "=+-@".Contains(value[0])) value = "'" + value;
        return value.IndexOfAny(new[] { Sep, '"', '\n', '\r' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}

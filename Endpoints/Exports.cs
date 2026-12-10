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
        var interviews = await db.Interviews.AsNoTracking().OrderBy(i => i.Id)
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
        sb.AppendLine(Csv("Κενό κελί = η ερώτηση δεν αφορούσε τον ερωτώμενο (δρομολόγηση) ή δεν απαντήθηκε (μόνο για Ε1)."));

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

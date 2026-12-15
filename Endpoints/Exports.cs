using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Survey;

namespace Survey1521.Endpoints;

/// <summary>
/// Exports for the manager. CSV: semicolon-separated UTF-8 with BOM, so Excel with Greek regional settings
/// opens them directly. SPSS: data.sav with variable and value labels.
/// </summary>
public static class Exports
{
    const char Sep = ';';

    public static void MapExports(this WebApplication app)
    {
        app.MapGet("/export/data.csv", ExportDataAsync).RequireAuthorization("Manager");
        app.MapGet("/export/data.sav", ExportSavAsync).RequireAuthorization("Manager");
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

        http.Response.ContentType = "text/csv; charset=utf-8";
        http.Response.Headers.ContentDisposition = $"attachment; filename=\"1521_survey_{clock.Now:yyyyMMdd_HHmm}.csv\"";

        await using var writer = new StreamWriter(http.Response.Body, new UTF8Encoding(true));
        await writer.WriteLineAsync(string.Join(Sep,
            new[] { "ID", "AGENT", "SUBMITTED_AT", "STATUS" }.Concat(columns.Select(c => c.Column))));

        await foreach (var row in ReadDataRowsAsync(db, columns, http.RequestAborted))
        {
            var sb = new StringBuilder();
            sb.Append(row.Id).Append(Sep)
              .Append(Csv(row.Agent)).Append(Sep)
              .Append(row.SubmittedAt.ToString("yyyy-MM-dd HH:mm:ss")).Append(Sep)
              .Append((int)row.Status);
            for (var k = 0; k < columns.Count; k++)
            {
                sb.Append(Sep);
                if (row.Cells[k] is { } v) sb.Append(columns[k].IsText ? Csv(v) : v);
            }
            await writer.WriteLineAsync(sb.ToString());
        }
    }

    /// <summary>
    /// The same data as data.csv as an SPSS file: variable labels (question texts), value labels (answer codes),
    /// measurement levels, SUBMITTED_AT as an SPSS date-time. Text columns are as wide as their longest answer.
    /// </summary>
    static async Task<IResult> ExportSavAsync(HttpContext http, AppDb db, Clock clock)
    {
        var columns = Questionnaire.Columns().ToList();
        static string Clean(string label)
        {
            // Labels like "Όχι → τέλος συνέντευξης" carry an agent instruction; keep only the answer.
            var arrow = label.IndexOf('→');
            return arrow > 0 ? label[..arrow].Trim() : label;
        }
        static int Digits(int max) => max.ToString(CultureInfo.InvariantCulture).Length;
        var mentioned = new[] { (0.0, "Δεν αναφέρθηκε"), (1.0, "Αναφέρθηκε") };

        var agent = new SavVariable { Name = "AGENT", Label = "Όνομα χρήστη συνεντευκτή" };
        var vars = new List<SavVariable>
        {
            new() { Name = "ID", Label = "Αύξων αριθμός συνέντευξης", Format = SavWriter.F(8, 0), Measure = SavMeasure.Scale },
            agent,
            new() { Name = "SUBMITTED_AT", Label = "Ημερομηνία και ώρα υποβολής", Format = SavWriter.DateTime20, Measure = SavMeasure.Scale },
            new()
            {
                Name = "STATUS", Label = "Κατάσταση", Format = SavWriter.F(1, 0),
                ValueLabels = new[] { (1.0, "Ολοκληρωμένη συνέντευξη"), (2.0, "Μη επιλέξιμος (S1 = Όχι)"), (4.0, "Ημιτελής συνέντευξη") },
            },
        };
        var columnVars = columns.Select(c =>
        {
            var q = c.Q;
            // Labels are cut at 255 bytes: the short distinguishing part goes first, the question text after it.
            if (c.IsText)
                return new SavVariable { Name = c.Column, Label = c.Column == q.TextVariable ? $"{q.Label} Άλλο (κείμενο) – {q.Text}" : $"{q.Label} {q.Text}" };
            if (q.Type == QuestionType.Multi)
                return new SavVariable
                {
                    Name = c.Column, Label = $"{q.Label} – {Clean(q.Options.First(o => o.Code == c.Code).Label)} – {q.Text}",
                    Format = SavWriter.F(1, 0), ValueLabels = mentioned,
                };
            var label = q.Type == QuestionType.Grid ? $"{q.Label}.{c.Code} {q.Items!.First(i => i.Code == c.Code).Label} – {q.Text}" : $"{q.Label} {q.Text}";
            return new SavVariable
            {
                Name = c.Column, Label = label, Format = SavWriter.F(Digits(q.Options.Max(o => o.Code)), 0),
                ValueLabels = q.Options.Select(o => ((double)o.Code, Clean(o.Label))).ToArray(),
            };
        }).ToList();
        vars.AddRange(columnVars);

        var rows = new List<object?[]>();
        await foreach (var row in ReadDataRowsAsync(db, columns, http.RequestAborted))
        {
            var values = new object?[vars.Count];
            values[0] = (double)row.Id;
            values[1] = row.Agent;
            values[2] = SavWriter.ToSpssDateTime(row.SubmittedAt);
            values[3] = (double)(int)row.Status;
            for (var k = 0; k < columns.Count; k++)
            {
                var cell = row.Cells[k];
                values[4 + k] = columns[k].IsText ? cell
                    : double.TryParse(cell, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) ? code : null;
            }
            rows.Add(values);
        }

        // String widths (in UTF-8 bytes) from the longest value, at least 1.
        int MaxBytes(int index) => Math.Max(1, rows.Select(r => r[index] is string s ? Encoding.UTF8.GetByteCount(s) : 0).DefaultIfEmpty(0).Max());
        agent.Width = MaxBytes(1);
        for (var k = 0; k < columns.Count; k++)
            if (columns[k].IsText) columnVars[k].Width = MaxBytes(4 + k);

        var bytes = SavWriter.Write(vars, rows, "Έρευνα χρηστών 1521", clock.Now);
        return Results.File(bytes, "application/x-spss-sav", $"1521_survey_{clock.Now:yyyyMMdd_HHmm}.sav");
    }

    record DataRow(int Id, string Agent, DateTime SubmittedAt, InterviewStatus Status, string?[] Cells);

    /// <summary>
    /// The interviews that reached the questionnaire, with one cell per export column: the answer code, the text,
    /// for multiple-choice columns 1 / 0 (0 only when the question was answered), null when there is no answer.
    /// </summary>
    static async IAsyncEnumerable<DataRow> ReadDataRowsAsync(AppDb db, List<(string Column, Question Q, int? Code, bool IsText)> columns,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var multiVars = Questionnaire.All.Where(q => q.Type == QuestionType.Multi).Select(q => q.Variable).ToHashSet();
        var agents = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Username, ct);
        // Only calls that reached the questionnaire (partial interviews included); the other call outcomes are on the Dashboard.
        var interviews = await db.Interviews.AsNoTracking()
            .Where(i => i.Status == InterviewStatus.Completed || i.Status == InterviewStatus.ScreenedOut
                        || (i.Status == InterviewStatus.Interrupted && db.Answers.Any(a => a.InterviewId == i.Id)))
            .OrderBy(i => i.Id)
            .Select(i => new { i.Id, i.AgentId, i.SubmittedAt, i.Status }).ToListAsync(ct);

        // Answers are streamed in interview order so the export never holds all of them in memory.
        await using var answers = db.Answers.AsNoTracking().OrderBy(a => a.InterviewId).ThenBy(a => a.Id)
            .Select(a => new { a.InterviewId, a.Variable, a.Value, a.Text })
            .AsAsyncEnumerable().GetAsyncEnumerator(ct);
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

            var cells = new string?[columns.Count];
            for (var k = 0; k < columns.Count; k++)
            {
                var c = columns[k];
                cells[k] = c.Q.Type == QuestionType.Multi
                    ? values.ContainsKey(c.Column) ? "1" : values.ContainsKey(c.Q.Variable) ? "0" : null
                    : values.GetValueOrDefault(c.Column);
            }
            yield return new DataRow(i.Id, agents.GetValueOrDefault(i.AgentId, i.AgentId.ToString()), i.SubmittedAt, i.Status, cells);
        }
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
        sb.AppendLine(Csv("Κενό κελί = η ερώτηση δεν αφορούσε τον ερωτώμενο (δρομολόγηση) ή η συνέντευξη έμεινε ημιτελής (STATUS = 4)."));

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

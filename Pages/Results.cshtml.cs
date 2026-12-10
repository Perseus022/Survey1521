using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Survey1521.Data;
using Survey1521.Survey;

namespace Survey1521.Pages;

public class ResultsModel(AppDb db) : PageModel
{
    public record Freq(string Label, int Count, double Percent);
    public record Table(string Variable, string Label, string Text, int Base, bool Multi, List<Freq> Rows);

    public int Completed { get; private set; }
    public List<(string Section, List<Table> Tables)> Sections { get; } = new();

    public async Task OnGetAsync()
    {
        var completed = db.Interviews.Where(i => i.Status == InterviewStatus.Completed);
        Completed = await completed.CountAsync();

        var answers = db.Answers.Where(a => completed.Any(i => i.Id == a.InterviewId));
        var counts = (await answers.Where(a => a.Value != null)
                .GroupBy(a => new { a.Variable, a.Value })
                .Select(g => new { g.Key.Variable, g.Key.Value, Count = g.Count() })
                .ToListAsync())
            .ToDictionary(x => (x.Variable, x.Value!.Value), x => x.Count);

        var multiVars = Questionnaire.All.Where(q => q.Type == QuestionType.Multi).Select(q => q.Variable).ToList();
        var multiBase = await answers.Where(a => multiVars.Contains(a.Variable))
            .GroupBy(a => a.Variable)
            .Select(g => new { Variable = g.Key, Count = g.Select(a => a.InterviewId).Distinct().Count() })
            .ToDictionaryAsync(x => x.Variable, x => x.Count);
        var textCounts = await answers.Where(a => a.Text != null && a.Variable == "E1").CountAsync();

        Table Build(string variable, string label, string text, Question q, bool multi)
        {
            var rows = q.Options.Select(o => (o.Label, Count: counts.GetValueOrDefault((variable, o.Code)))).ToList();
            var @base = multi ? multiBase.GetValueOrDefault(variable) : rows.Sum(r => r.Count);
            return new Table(variable, label, text, @base, multi,
                rows.Select(r => new Freq(r.Label, r.Count, @base == 0 ? 0 : 100.0 * r.Count / @base)).ToList());
        }

        foreach (var s in Questionnaire.Sections)
        {
            var tables = new List<Table>();
            foreach (var q in s.Questions.Where(q => q.Variable != Questionnaire.ScreenerVariable))
            {
                switch (q.Type)
                {
                    case QuestionType.Single: tables.Add(Build(q.Variable, q.Label, q.Text, q, false)); break;
                    case QuestionType.Multi: tables.Add(Build(q.Variable, q.Label, q.Text, q, true)); break;
                    case QuestionType.Grid:
                        foreach (var item in q.Items!)
                            tables.Add(Build(q.ItemVariable(item.Code), $"{q.Label}.{item.Code}", item.Label, q, false));
                        break;
                    case QuestionType.Open:
                        tables.Add(new Table(q.Variable, q.Label, q.Text, textCounts, false, new()));
                        break;
                }
            }
            if (tables.Count > 0) Sections.Add((s.Title, tables));
        }
    }
}

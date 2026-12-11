using Survey1521.Data;

namespace Survey1521.Survey;

public record ValidationResult(InterviewStatus Status, List<InterviewAnswer> Answers, List<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Server-side check of a submitted interview. Applies the questionnaire's routing (answers to questions
/// that do not apply are dropped), checks that every applicable question is answered with a valid code,
/// and turns the answers into rows for storage.
/// </summary>
public static class AnswerValidator
{
    public const int MaxOpenTextLength = 4000;
    public const int MaxOtherTextLength = 500;

    /// <param name="allowPartial">
    /// The agent chose to save an unfinished interview: unanswered questions are not errors and the interview is
    /// saved as <see cref="InterviewStatus.Interrupted"/> with the answers it has. S1 must still be answered,
    /// and answers that are given must still be valid.
    /// </param>
    public static ValidationResult Validate(IReadOnlyDictionary<string, string[]>? raw, bool allowPartial = false)
    {
        raw ??= new Dictionary<string, string[]>();
        var errors = new List<string>();
        var missing = new List<string>(); // unanswered questions: errors, unless the interview is saved as partial
        var rows = new List<InterviewAnswer>();
        var singles = new Dictionary<string, int>(); // for routing

        string[] Values(string key) =>
            raw.TryGetValue(key, out var v) && v is not null
                ? v.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToArray()
                : Array.Empty<string>();

        int? ParseCode(Question q, string[] values, Option[] allowed, string label)
        {
            if (values.Length == 0)
            {
                if (q.Required) missing.Add($"{label}: δεν έχει απαντηθεί.");
                return null;
            }
            if (values.Length > 1 || !int.TryParse(values[0], out var code) || allowed.All(o => o.Code != code))
            {
                errors.Add($"{label}: μη έγκυρη απάντηση.");
                return null;
            }
            return code;
        }

        var screener = Questionnaire.Get(Questionnaire.ScreenerVariable);
        var s1 = ParseCode(screener, Values(screener.Variable), screener.Options, screener.Label);
        if (s1 is null) return new ValidationResult(InterviewStatus.Completed, rows, errors.Concat(missing).ToList());
        rows.Add(new InterviewAnswer { Variable = screener.Variable, Value = s1 });

        if (s1 == 2)
            return new ValidationResult(InterviewStatus.ScreenedOut, rows, errors);

        singles[screener.Variable] = s1.Value;

        foreach (var q in Questionnaire.All.Where(q => q.Variable != Questionnaire.ScreenerVariable))
        {
            if (q.Condition is { } c && !(singles.TryGetValue(c.Variable, out var cv) && c.Values.Contains(cv)))
                continue; // not applicable: anything sent for it is ignored

            switch (q.Type)
            {
                case QuestionType.Single:
                {
                    var code = ParseCode(q, Values(q.Variable), q.Options, q.Label);
                    if (code is null) break;
                    singles[q.Variable] = code.Value;
                    rows.Add(new InterviewAnswer { Variable = q.Variable, Value = code });

                    if (q.Options.First(o => o.Code == code).NeedsText)
                    {
                        var text = Values(q.TextVariable).FirstOrDefault();
                        if (string.IsNullOrEmpty(text)) missing.Add($"{q.Label}: συμπληρώστε το «Άλλο».");
                        else if (text.Length > MaxOtherTextLength) errors.Add($"{q.Label}: το κείμενο «Άλλο» είναι πολύ μεγάλο.");
                        else rows.Add(new InterviewAnswer { Variable = q.TextVariable, Text = text });
                    }
                    break;
                }

                case QuestionType.Multi:
                {
                    var values = Values(q.Variable).Distinct().ToArray();
                    if (values.Length == 0)
                    {
                        if (q.Required) missing.Add($"{q.Label}: δεν έχει απαντηθεί.");
                        break;
                    }
                    var codes = new List<int>();
                    foreach (var v in values)
                    {
                        if (int.TryParse(v, out var code) && q.Options.Any(o => o.Code == code)) codes.Add(code);
                        else { errors.Add($"{q.Label}: μη έγκυρη απάντηση."); codes.Clear(); break; }
                    }
                    if (codes.Count == 0) break;
                    if (codes.Count > 1 && q.Options.Any(o => o.Exclusive && codes.Contains(o.Code)))
                    {
                        errors.Add($"{q.Label}: το «ΔΓ/ΔΑ» δεν συνδυάζεται με άλλες απαντήσεις.");
                        break;
                    }
                    rows.AddRange(codes.Order().Select(code => new InterviewAnswer { Variable = q.Variable, Value = code }));
                    break;
                }

                case QuestionType.Grid:
                    foreach (var item in q.Items!)
                    {
                        var v = q.ItemVariable(item.Code);
                        var code = ParseCode(q, Values(v), q.Options, $"{q.Label}.{item.Code}");
                        if (code is not null) rows.Add(new InterviewAnswer { Variable = v, Value = code });
                    }
                    break;

                case QuestionType.Open:
                {
                    var text = Values(q.Variable).FirstOrDefault();
                    if (string.IsNullOrEmpty(text))
                    {
                        if (q.Required) missing.Add($"{q.Label}: δεν έχει απαντηθεί.");
                    }
                    else if (text.Length > MaxOpenTextLength) errors.Add($"{q.Label}: το κείμενο είναι πολύ μεγάλο (έως {MaxOpenTextLength} χαρακτήρες).");
                    else rows.Add(new InterviewAnswer { Variable = q.Variable, Text = text });
                    break;
                }
            }
        }

        if (missing.Count == 0) return new ValidationResult(InterviewStatus.Completed, rows, errors);
        if (allowPartial) return new ValidationResult(InterviewStatus.Interrupted, rows, errors);
        return new ValidationResult(InterviewStatus.Completed, rows, errors.Concat(missing).ToList());
    }
}

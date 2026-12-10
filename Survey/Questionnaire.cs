namespace Survey1521.Survey;

public enum QuestionType { Single, Multi, Grid, Open }

public record Option(int Code, string Label, bool Exclusive = false, bool NeedsText = false);

public record ShowIf(string Variable, int[] Values);

public record Question(
    string Variable,          // database / export variable name, e.g. "C1"
    string Label,             // label shown to the agent, e.g. "Γ1"
    string Text,
    QuestionType Type,
    Option[] Options,
    string? Instruction = null,
    ShowIf? Condition = null,
    Option[]? Items = null,   // grid rows (Grid only); stored as Variable_Code
    bool Required = true,
    bool Horizontal = false)
{
    public string TextVariable => Variable + "_OTH";
    public string ItemVariable(int code) => $"{Variable}_{code}";
}

public record Section(string Title, Question[] Questions);

/// <summary>
/// The 1521 user survey (final questionnaire, AFTER FIELD, 04/12/2026), adapted for CATI entry.
/// Codes are kept exactly as in the questionnaire, including its "don't know / no answer" codes.
/// </summary>
public static class Questionnaire
{
    public const string ScreenerVariable = "S1";

    static Option[] Opts(params (int code, string label)[] o) => o.Select(x => new Option(x.code, x.label)).ToArray();

    static Option[] Scale5 => new[]
    {
        new Option(1, "1 Καθόλου"), new Option(2, "2"), new Option(3, "3"), new Option(4, "4"),
        new Option(5, "5 Απόλυτα"), new Option(99, "ΔΓ/ΔΑ"),
    };

    public const string Introduction =
        "Καλημέρα/Καλησπέρα σας. Καλούμε εκ μέρους του Ενιαίου Αριθμού Εξυπηρέτησης Φορολογουμένων 1521 και θα θέλαμε την άποψή σας " +
        "σχετικά με την πρόσφατη επικοινωνία σας. Θα θέλατε να διαθέσετε περίπου πέντε με δέκα λεπτά από το χρόνο σας για να απαντήσετε " +
        "στις ερωτήσεις που θα σας κάνουμε; Η έρευνα είναι ανώνυμη και εμπιστευτική και ακολουθεί τον Κανονισμό για την Προστασία των " +
        "Προσωπικών Δεδομένων (GDPR 2016/679).";

    public static readonly Section[] Sections =
    {
        new("Αρχική ερώτηση", new[]
        {
            new Question("S1", "S1", "Έχετε επικοινωνήσει το τελευταίο δίμηνο τηλεφωνικά με το 1521;", QuestionType.Single,
                Opts((1, "Ναι"), (2, "Όχι → τέλος συνέντευξης")), Horizontal: true),
        }),

        new("Ενότητα Α – Αιτίες & Λόγοι Επικοινωνίας με 1521", new[]
        {
            new Question("A1", "A1",
                "Στην πρόσφατη (τελευταία) επικοινωνία σας με τον αριθμό 1521, καλέσατε για να ενημερωθείτε γενικά για κάποιο θέμα ή κυρίως για να διεκπεραιώσετε/ προχωρήσετε/ επιλύσετε συγκεκριμένο θέμα που σας απασχολούσε;",
                QuestionType.Single,
                Opts((1, "Για ενημέρωση"), (2, "Για διεκπεραίωση/επίλυση/προώθηση θέματος"), (3, "Και τα δύο"), (4, "ΔΓ/ΔΑ"))),

            new Question("A2", "A2", "Για ποιο θέμα επικοινωνήσατε με το 1521;", QuestionType.Multi,
                new[]
                {
                    new Option(1, "Θέματα φορολογίας εισοδήματος"),
                    new Option(2, "Θέματα Μητρώου"),
                    new Option(3, "Κοινωνική Πολιτική & Επιδόματα"),
                    new Option(4, "Θέματα φορολογίας κεφαλαίου"),
                    new Option(5, "Θέματα Οχημάτων"),
                    new Option(6, "Θέματα Ελληνικών Λογιστικών Προτύπων & myDATA"),
                    new Option(7, "Θέματα ΦΠΑ, Τελών & Ειδικών Φορολογιών"),
                    new Option(8, "Θέματα Είσπραξης Δημοσίων Εσόδων"),
                    new Option(9, "Εφαρμογές κινητών συσκευών"),
                    new Option(10, "Θέματα Φορολογικών Ελέγχων"),
                    new Option(11, "Θέματα Πλοίων και Ναυτιλιακών Εταιρειών"),
                    new Option(12, "Θέματα Τελωνείου"),
                    new Option(99, "ΔΓ/ΔΑ", Exclusive: true),
                },
                "ΠΟΛΛΑΠΛΗ ΕΠΙΛΟΓΗ – Αυθόρμητες απαντήσεις. Αν δυσκολεύεται να θυμηθεί, διαβάστε."),

            new Question("A3", "A3", "Με ποιο τρόπο έγινε η επικοινωνία σας με το 1521;", QuestionType.Single,
                Opts((1, "Τηλέφωνο"), (2, "Ψηφιακό αίτημα μέσω web"), (3, "Με τηλέφωνο και με ψηφιακό αίτημα μέσω web"), (99, "ΔΓ/ΔΑ")),
                "Διαβάστε 1–3"),

            new Question("A4", "A4", "Επικοινωνήσατε για κάποιο θέμα που αφορά εσάς προσωπικά ή επικοινωνήσατε εκ μέρους άλλου προσώπου;",
                QuestionType.Single,
                Opts((1, "Για θέμα που αφορά εμένα προσωπικά"), (2, "Επικοινώνησα εκ μέρους άλλου προσώπου"), (99, "ΔΓ/ΔΑ"))),

            new Question("A5", "A5", "Και με ποια ιδιότητα επικοινωνήσατε;", QuestionType.Single,
                Opts((1, "Συγγενής"), (2, "Λογιστής"), (3, "Δικηγόρος"), (4, "Δικαστικός συμπαραστάτης"), (5, "Άλλη")),
                Condition: new ShowIf("A4", new[] { 2 })),
        }),

        new("Ενότητα Β – Συχνότητα & Επαναληψιμότητα Επικοινωνίας", new[]
        {
            new Question("B1", "Β1", "Πόσες φορές χρειάστηκε να επικοινωνήσετε συνολικά με το 1521 μέχρι να επιλυθεί το αίτημά σας;",
                QuestionType.Single,
                Opts((1, "1"), (2, "2"), (3, "3"), (4, "4"), (5, "5"), (6, "6-7"), (7, "8-10"), (8, "11+"), (99, "ΔΓ/ΔΑ")),
                Horizontal: true),

            new Question("B2", "Β2", "Σχετικά με το παραπάνω θέμα σας, η επανάληψη επικοινωνίας σας με το 1521 έγινε με:", QuestionType.Single,
                Opts((1, "Τηλέφωνο"), (2, "Ψηφιακό αίτημα μέσω web"), (3, "Με τηλέφωνο και με ψηφιακό αίτημα μέσω web"), (4, "ΔΓ/ΔΑ")),
                "Διαβάστε 1–3", new ShowIf("B1", new[] { 2, 3, 4, 5, 6, 7, 8 })),
        }),

        new("Ενότητα Γ – Έκβαση Επικοινωνίας & Επόμενα Βήματα", new[]
        {
            new Question("C1", "Γ1", "Τι από τα παρακάτω ισχύει ως προς την εξυπηρέτηση που λάβατε;", QuestionType.Single,
                Opts((1, "Λύθηκε το θέμα μου / έλαβα την πληροφόρηση που ήθελα"),
                     (2, "Πήρα την πληροφόρηση που ήθελα αλλά χρειάζονται περαιτέρω βήματα για να λυθεί το θέμα μου"),
                     (3, "Δε λύθηκε το θέμα μου"), (4, "ΔΓ/ΔΑ")),
                "Διαβάστε 1–3"),

            new Question("C2", "Γ2", "Σε πόσο χρόνο έλυσε το 1521 το θέμα σας;", QuestionType.Single,
                Opts((1, "Την ίδια μέρα που επικοινώνησα"), (2, "2 - 3 ημέρες μετά την κλήση μου"), (3, "Εντός 1 εβδομάδας από την κλήση μου"),
                     (4, "Περισσότερο από 1 εβδομάδα μετά την κλήση μου"), (99, "ΔΓ/ΔΑ")),
                "Διαβάστε 1–4", new ShowIf("C1", new[] { 1 })),

            new Question("C3", "Γ3", "Ποια ήταν τα περαιτέρω βήματα;", QuestionType.Single,
                Opts((1, "Να κάνω ενέργειες και να επανέλθω"), (2, "Να κλείσω ραντεβού"), (99, "ΔΓ/ΔΑ")),
                "Διαβάστε 1–2", new ShowIf("C1", new[] { 2 })),

            new Question("C4", "Γ4", "Τι από τα παρακάτω ισχύει σχετικά με τη μη επίλυση του θέματος;", QuestionType.Single,
                new[]
                {
                    new Option(1, "Να κάνω ενέργειες και να επανέλθω"),
                    new Option(2, "Το θέμα μου δεν λύνεται"),
                    new Option(3, "Δε συμφωνώ με την απάντηση του φορέα"),
                    new Option(4, "Περιμένω απάντηση"),
                    new Option(5, "Χρειάστηκε / χρειάζεται να επισκεφθώ την αρμόδια υπηρεσία"),
                    new Option(6, "Άλλο (προσδιορίστε)", NeedsText: true),
                    new Option(99, "ΔΓ/ΔΑ"),
                },
                "Διαβάστε 1–5", new ShowIf("C1", new[] { 3 })),
        }),

        new("Ενότητα Δ – Ικανοποίηση Χρηστών", new[]
        {
            new Question("D1", "Δ1",
                "Για κάθε μία από τις παρακάτω ιδιότητες που αφορούν στο τηλεφωνικό κέντρο 1521 θα ήθελα να μου πείτε πόσο ικανοποιημένος/η είστε βάσει της τελευταίας σας επαφής, σε μία κλίμακα από το 1 έως το 5, όπου 1 καθόλου ικανοποιημένος/η και 5 πολύ ικανοποιημένος/η:",
                QuestionType.Grid, Scale5, "Μία απάντηση ανά χαρακτηριστικό – διαβάστε",
                Items: new[]
                {
                    new Option(1, "Από τον χρόνο αναμονής στο τηλέφωνο μέχρι να εξυπηρετηθείτε"),
                    new Option(2, "Από την ευγένεια του / της εκπροσώπου και τη διάθεση να εξυπηρετήσει"),
                    new Option(3, "Από τον επαγγελματισμό του/της και την υπομονή του/της"),
                    new Option(4, "Από την ταχύτητα κατανόησης του θέματός σας από τον άνθρωπο που σας εξυπηρέτησε"),
                    new Option(5, "Από την επάρκεια γνώσεων και εμπειρίας του προσωπικού"),
                    new Option(6, "Από τις διερευνητικές ερωτήσεις που έκανε ο εκπρόσωπος για να καταλάβει ποιο ήταν ακριβώς το πρόβλημα"),
                    new Option(7, "Από την αποτελεσματικότητα στην επίλυση του θέματος – τη λύση που πρότεινε / που έδωσε"),
                    new Option(8, "Από τη σαφήνεια στην ενημέρωσή σας"),
                    new Option(9, "Από την καθοδήγηση στη χρήση ηλεκτρονικών υπηρεσιών"),
                }),

            new Question("D2", "Δ2", "Πόσο εύκολο ή δύσκολο ήταν για εσάς συνολικά να ολοκληρώσετε την υπόθεσή σας στο τηλεφωνικό κέντρο 1521;",
                QuestionType.Single,
                Opts((1, "Πολύ δύσκολο"), (2, "Αρκετά δύσκολο"), (3, "Ούτε εύκολο ούτε δύσκολο"), (4, "Αρκετά εύκολο"), (5, "Πολύ εύκολο"), (6, "ΔΓ/ΔΑ"))),

            new Question("D3", "Δ3",
                "Πόσο ικανοποιημένος/η είστε συνολικά από την εξυπηρέτηση που λάβατε από το 1521 (τηλεφωνικά ή/και ψηφιακά) τους τελευταίους δύο (2) μήνες, σε μία κλίμακα από το 1 έως το 5, όπου 1 καθόλου ικανοποιημένος/η και 5 πολύ ικανοποιημένος/η;",
                QuestionType.Single, Scale5, Horizontal: true),

            new Question("D4", "Δ4", "Έχετε χρησιμοποιήσει την ιστοσελίδα εξυπηρέτησης του 1521, προκειμένου να αναζητήσετε κάποια πληροφορία;",
                QuestionType.Single, Opts((1, "Ναι"), (2, "Όχι"), (99, "ΔΓ/ΔΑ")), "Διαβάστε 1–2", Horizontal: true),

            new Question("D5", "Δ5",
                "Πόσο ικανοποιημένος/η είστε από την ευκολία πλοήγησης και τη χρήση της ιστοσελίδας, σε μία κλίμακα από το 1 έως το 5, όπου 1 καθόλου ικανοποιημένος/η και 5 πολύ ικανοποιημένος/η;",
                QuestionType.Single, Scale5, Condition: new ShowIf("D4", new[] { 1 }), Horizontal: true),
        }),

        new("Ενότητα Ε – Προτάσεις Βελτίωσης 1521 & Συστάσεις", new[]
        {
            new Question("E1", "Ε1", "Τι θα μπορούσε να αλλάξει ή να βελτιώσει το 1521 ώστε να παρέχει καλύτερες υπηρεσίες στον πολίτη στο μέλλον;",
                QuestionType.Open, Array.Empty<Option>(), "Ανοιχτή ερώτηση – καταγράψτε την απάντηση", Required: false),

            new Question("E2", "Ε2",
                "Σε μία κλίμακα από το 1 έως το 5, όπου το 1 σημαίνει καθόλου πιθανό και 5 σημαίνει εξαιρετικά πιθανό, πόσο πιθανό θα ήταν για εσάς να συστήσετε το 1521 σε κάποιον φίλο/γνωστό/συγγενή κ.λπ.;",
                QuestionType.Single, Scale5, Horizontal: true),
        }),

        new("Δημογραφικά", new[]
        {
            new Question("F1", "F1", "Το φύλο σας:", QuestionType.Single, Opts((1, "Άνδρας"), (2, "Γυναίκα")),
                "Κωδικοποιήστε από τη φωνή", Horizontal: true),

            new Question("F2", "F2", "Σε ποια από τις παρακάτω ηλικιακές κατηγορίες ανήκετε;", QuestionType.Single,
                Opts((1, "17–24"), (2, "25–39"), (3, "40–54"), (4, "55–64"), (5, "65+")), Horizontal: true),

            new Question("F3", "F3", "Σε ποια Περιφέρεια κατοικείτε;", QuestionType.Single,
                Opts((1, "Ανατολική Μακεδονία & Θράκη"), (2, "Κεντρική Μακεδονία (εκτός Ν. Θεσσαλονίκης)"), (3, "Δυτική Μακεδονία"),
                     (4, "Ήπειρος"), (5, "Θεσσαλία"), (6, "Ιόνια νησιά"), (7, "Δυτική Ελλάδα"), (8, "Στερεά Ελλάδα"),
                     (9, "Πελοπόννησος"), (10, "Βόρειο Αιγαίο"), (11, "Νότιο Αιγαίο"), (12, "Κρήτη"), (13, "Νομός Αττικής"),
                     (14, "Νομός Θεσσαλονίκης"))),

            new Question("F4", "F4", "Ποιο είναι το υψηλότερο επίπεδο εκπαίδευσης που έχετε ολοκληρώσει;", QuestionType.Single,
                Opts((1, "Α΄ βάθμια – Στοιχειώδης εκπαίδευση"), (2, "Β΄ βάθμια – Μέση εκπαίδευση"), (3, "Γ΄ βάθμια – Ανώτερη / Ανώτατη εκπαίδευση"),
                     (4, "Μεταπτυχιακό – Διδακτορικό"), (5, "ΔΓ/ΔΑ"))),

            new Question("F5", "F5", "Ποιο είναι το κύριο επάγγελμα-ιδιότητά σας;", QuestionType.Single,
                Opts((1, "Μισθωτός Δημοσίου"), (2, "Μισθωτός Ιδιωτικού"), (3, "Αυτοαπασχολούμενος"), (4, "Φοιτητής / Μαθητής"),
                     (5, "Οικιακές ασχολίες"), (6, "Συνταξιούχος"), (7, "Άνεργος"), (8, "Δεν απαντώ"))),

            new Question("F6", "F6", "Ποια είναι η εθνικότητά σας;", QuestionType.Single,
                Opts((1, "Ελληνική"), (2, "Άλλη"), (3, "ΔΑ")), Horizontal: true),
        }),
    };

    public static IEnumerable<Question> All => Sections.SelectMany(s => s.Questions);

    public static Question Get(string variable) => All.First(q => q.Variable == variable);

    /// <summary>Export columns in questionnaire order: (column name, source question).</summary>
    public static IEnumerable<(string Column, Question Q, int? Code, bool IsText)> Columns()
    {
        foreach (var q in All)
        {
            switch (q.Type)
            {
                case QuestionType.Multi:
                    foreach (var o in q.Options) yield return (q.ItemVariable(o.Code), q, o.Code, false);
                    break;
                case QuestionType.Grid:
                    foreach (var i in q.Items!) yield return (q.ItemVariable(i.Code), q, i.Code, false);
                    break;
                case QuestionType.Open:
                    yield return (q.Variable, q, null, true);
                    break;
                default:
                    yield return (q.Variable, q, null, false);
                    if (q.Options.Any(o => o.NeedsText)) yield return (q.TextVariable, q, null, true);
                    break;
            }
        }
    }
}

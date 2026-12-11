"""
Builds the clickable demo of the interview form inside 1521_Survey_Workflow.html.

The demo is the real /Interview page of the running application (same HTML, CSS and JavaScript),
with the call to the server replaced by a stand-in: Submit behaves as in the application but
nothing is sent or saved. The result is one self-contained HTML file that can be emailed.

Usage (application running in Development on port 5181):
    python scripts/build_demo.py http://localhost:5181 agent01 agentpass1 ../1521_Survey_Workflow.html
    python scripts/build_demo.py http://localhost:5181 agent01 agentpass1 ../1521_Survey_Workflow_EL.html el
"""
import html
import http.cookiejar
import re
import sys
import urllib.parse
import urllib.request

base, user, password, target = sys.argv[1:5]
lang = sys.argv[5] if len(sys.argv) > 5 else "en"

TEXT = {
    "en": {
        "record": "Show what would be saved (codes)", "var": "Variable", "val": "Code / text", "agent": "Demo agent",
        "banner": "Demo of the agent screen – it works like the real application, but nothing is sent or saved.",
        "title": "5. Try the survey yourself",
        "intro": "Below is the agent's screen from the application. Click through it as an agent would: answer "
                 "<b>S1 = Ναι</b> to start, try different answers to see the skip rules, press the orange <b>Υποβολή ημιτελούς συνέντευξης</b> "
                 "with questions missing to see the warning (a partial interview can still be saved with the answers given), and submit to see the form clear for the next call. The buttons under <b>«Κλήση χωρίς συνέντευξη»</b> record a call "
                 "that did not become an interview (no answer, voicemail, wrong number, refused, interrupted) with one click. After each submit you can open "
                 "<i>“Show what would be saved”</i> to see the codes that would be stored. <b>Nothing is saved anywhere.</b>",
        "open": "Open the demo in a full window", "frame": "Survey demo",
    },
    "el": {
        "record": "Εμφάνιση του τι θα αποθηκευόταν (κωδικοί)", "var": "Μεταβλητή", "val": "Κωδικός / κείμενο", "agent": "Συνεντευκτής επίδειξης",
        "banner": "Επίδειξη της οθόνης του συνεντευκτή – λειτουργεί όπως η πραγματική εφαρμογή, αλλά τίποτα δεν αποστέλλεται ούτε αποθηκεύεται.",
        "title": "5. Δοκιμάστε την έρευνα",
        "intro": "Παρακάτω είναι η οθόνη του συνεντευκτή από την εφαρμογή. Συμπληρώστε τη όπως θα έκανε ένας συνεντευκτής: απαντήστε "
                 "<b>S1 = Ναι</b> για να ξεκινήσετε, δοκιμάστε διαφορετικές απαντήσεις για να δείτε τη δρομολόγηση, πατήστε το πορτοκαλί <b>Υποβολή ημιτελούς συνέντευξης</b> "
                 "με αναπάντητες ερωτήσεις για να δείτε την προειδοποίηση (μια ημιτελής συνέντευξη μπορεί να αποθηκευτεί με όσες απαντήσεις δόθηκαν), και υποβάλετε για να δείτε τη φόρμα να καθαρίζει για την επόμενη κλήση. "
                 "Τα κουμπιά «Κλήση χωρίς συνέντευξη» καταγράφουν με ένα κλικ μια κλήση που δεν έγινε συνέντευξη (δεν απαντά, τηλεφωνητής, "
                 "λάθος αριθμός, άρνηση, διακοπή). "
                 "Μετά από κάθε υποβολή μπορείτε να ανοίξετε το <i>«Εμφάνιση του τι θα αποθηκευόταν»</i> για να δείτε τους κωδικούς που θα "
                 "καταγράφονταν. <b>Τίποτα δεν αποθηκεύεται πουθενά.</b>",
        "open": "Άνοιγμα της επίδειξης σε πλήρες παράθυρο", "frame": "Επίδειξη ερωτηματολογίου",
    },
}[lang]

jar = http.cookiejar.CookieJar()
opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))


def get(path):
    with opener.open(base + path) as r:
        return r.read().decode("utf-8")


# Sign in as an agent.
login = get("/Login")
token = re.search(r'name="__RequestVerificationToken" type="hidden" value="([^"]+)"', login).group(1)
data = urllib.parse.urlencode({"Username": user, "Password": password, "__RequestVerificationToken": token}).encode()
opener.open(base + "/Login", data).read()

page = get("/Interview")
if 'id="interview"' not in page:
    sys.exit("Could not open /Interview - check the agent username and password.")

css_path = re.search(r'href="(/css/site\.css[^"]*)"', page).group(1)
js_path = re.search(r'src="(/js/interview\.js[^"]*)"', page).group(1)
css = get(css_path)
js = get(js_path)

# Stand-in for the server: answers stay in the browser; the response mimics /api/interviews.
stub = r"""
(function () {
  let id = 0, completed = 0, screened = 0, calls = 0, answered = 0;
  const outcomes = { 3: ['Refused', 'Άρνηση'], 4: ['Interrupted', 'Διακοπή'], 5: ['NoAnswer', 'Δεν απαντά / κατειλημμένο'],
                     6: ['Voicemail', 'Τηλεφωνητής'], 7: ['InvalidNumber', 'Λάθος / ανενεργός αριθμός'] };
  const labels = {};
  document.querySelectorAll('.q').forEach(q => { labels[q.dataset.var] = q.dataset.label; });
  window.fetch = async function (url, opts) {
    const body = JSON.parse(opts.body);
    id++; calls++;
    let out, label;
    if (body.outcome) {
      [out, label] = outcomes[body.outcome];
      if (body.outcome <= 4) answered++;
    } else {
      const a = body.answers;
      out = (a.S1 || [])[0] === '2' ? 'ScreenedOut' : body.partial ? 'Interrupted' : 'Completed';
      label = { Completed: 'Ολοκληρωμένη', ScreenedOut: 'Μη επιλέξιμος', Interrupted: 'Ημιτελής' }[out];
      if (out === 'Completed') completed++; else if (out === 'ScreenedOut') screened++;
      answered++;
      setTimeout(() => showRecord(id, a), 30);
    }
    return new Response(JSON.stringify({ id, status: out, label, todayCompleted: completed, todayScreenedOut: screened,
                                         todayCalls: calls, todayAnswered: answered }),
      { status: 200, headers: { 'Content-Type': 'application/json' } });
  };
  function showRecord(n, a) {
    const flash = document.getElementById('flash');
    const d = document.createElement('details');
    d.className = 'demo-record';
    const rows = Object.entries(a).map(([k, v]) =>
      '<tr><td>' + k + '</td><td>' + v.map(x => x.replace(/[&<>]/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;'}[c]))).join(', ') + '</td></tr>').join('');
    d.innerHTML = '<summary>__RECORD__</summary><table><tr><th>__VAR__</th><th>__VAL__</th></tr>' + rows + '</table>';
    flash.appendChild(d);
  }
})();
"""

stub = stub.replace("__RECORD__", TEXT["record"]).replace("__VAR__", TEXT["var"]).replace("__VAL__", TEXT["val"])

demo_css = """
.demo-banner { background:#fff4e5; color:#7a3306; border:1px solid #f3c58b; border-radius:8px; padding:.6rem 1rem; margin-bottom:1rem; font-weight:600; }
.demo-record { margin-top:.5rem; font-weight:400; color:var(--text); }
.demo-record summary { cursor:pointer; color:var(--accent); font-weight:600; }
.demo-record table { border-collapse:collapse; margin-top:.4rem; font-size:.85rem; background:#fff; }
.demo-record td, .demo-record th { border:1px solid var(--line); padding:.2rem .6rem; text-align:left; }
.topbar nav a { pointer-events:none; }
"""

demo = page
demo = re.sub(r'<link rel="stylesheet" href="/css/site\.css[^"]*" />', "<style>" + css + demo_css + "</style>", demo)
demo = re.sub(r'<script src="/js/interview\.js[^"]*"></script>', "<script>" + stub + "</script><script>" + js + "</script>", demo)
# No account, no sign-out, no links to other pages in the demo.
demo = re.sub(r'<div class="user">.*?</div>', '<div class="user"><span>' + TEXT["agent"] + '</span></div>', demo, flags=re.S)
demo = re.sub(r'<input name="__RequestVerificationToken"[^>]*>', "", demo)
demo = re.sub(r'data-token="[^"]*"', 'data-token="demo"', demo)
demo = demo.replace(
    '<div class="status-bar">',
    '<div class="demo-banner">' + TEXT["banner"] + '</div>\n<div class="status-bar">', 1)
demo = demo.replace("position: sticky; top: 46px", "position: sticky; top: 0")
# The demo starts with today's counters at zero.
demo = re.sub(r'(id="today-(?:completed|screened|calls)">)\d+<', r"\g<1>0<", demo)
demo = re.sub(r'(id="today-answered"[^>]*>)[^<]*<', r"\g<1>—<", demo)

section = f"""<!--DEMO-START-->
<h2>{TEXT["title"]}</h2>
<p>{TEXT["intro"]}</p>
<p><button type="button" class="demo-open" onclick="(function(){{var w=window.open('','_blank');w.document.open();w.document.write(document.getElementById('demo-frame').getAttribute('srcdoc'));w.document.close();}})()">{TEXT["open"]}</button></p>
<iframe id="demo-frame" title="{TEXT["frame"]}" srcdoc="{html.escape(demo, quote=True)}"></iframe>
<!--DEMO-END-->"""

with open(target, encoding="utf-8") as f:
    doc = f.read()
doc = re.sub(r"<!--DEMO-START-->.*?<!--DEMO-END-->", lambda m: section, doc, flags=re.S)
style = """  #demo-frame { width: 100%; height: 900px; border: 1px solid var(--line); border-radius: 8px; background: #f4f6f9; }
  .demo-open { font: inherit; font-weight: 600; padding: 8px 14px; border-radius: 6px; border: 1px solid #b9c6dc; background: #fff; color: var(--accent); cursor: pointer; }
  .demo-open:hover { background: var(--accent-soft); }
  @media print { #demo-frame, .demo-open { display: none; } }
"""
if "#demo-frame" not in doc:
    doc = doc.replace("</style>", style + "</style>", 1)
with open(target, "w", encoding="utf-8") as f:
    f.write(doc)
print(f"Demo written into {target} ({len(doc) // 1024} KB)")

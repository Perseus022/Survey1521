// Goals page: asks the server for the estimates of the values in the form while the manager types.
(function () {
    const form = document.getElementById('goals-form');
    const table = document.getElementById('preview');
    const errors = document.getElementById('preview-errors');
    if (!form || !table) return;

    const field = name => table.querySelector(`[data-f="${name}"]`);
    const plural = (n, one, many) => `${n} ${n === 1 ? one : many}`;

    function badge(ok, text) {
        const span = document.createElement('span');
        span.className = 'badge ' + (ok ? 'ok' : 'err');
        span.textContent = (ok ? '✓ ' : '! ') + text;
        return span;
    }

    function renderEnds(p) {
        const proj = field('projectedCell');
        proj.replaceChildren();
        if (p.done) proj.append(badge(true, 'Ο στόχος επιτεύχθηκε'));
        else if (p.projected) {
            proj.append(`λήξη ${p.projected} `);
            if (p.daysLate > 0) proj.append(badge(false, plural(p.daysLate, 'εργάσιμη', 'εργάσιμες') + ' καθυστέρηση'));
            else if (p.daysLate < 0) proj.append(badge(true, plural(-p.daysLate, 'εργάσιμη', 'εργάσιμες') + ' νωρίτερα'));
            else proj.append(badge(true, 'Εντός χρόνου'));
        } else {
            const m = document.createElement('span');
            m.className = 'muted';
            m.textContent = 'Θα υπολογιστεί μετά την πρώτη ολοκληρωμένη ημέρα.';
            proj.append(m);
        }

        const wa = field('withAgentsCell');
        wa.replaceChildren();
        if (p.done) wa.textContent = '—';
        else if (p.withAgents) {
            wa.append(`λήξη περίπου ${p.withAgents} `);
            wa.append(p.withAgentsLate ? badge(false, 'μετά την προθεσμία') : badge(true, 'εντός προθεσμίας'));
        } else {
            const m = document.createElement('span');
            m.className = 'muted';
            m.textContent = 'Συμπληρώστε τους διαθέσιμους συνεντευκτές.';
            wa.append(m);
        }
    }

    function render(p) {
        for (const key of ['period', 'dailyTarget', 'agentsForDaily', 'neededToday', 'daysLeft', 'agentsNeeded', 'perAgent',
                           'minutesPerCall', 'callsPerAgent', 'assumedPerAgent', 'callsNeeded'])
            field(key).textContent = p[key];
        const measured = document.querySelector('[data-f="measured"]');
        measured.hidden = !p.measured;
        measured.textContent = p.measured || '';
        field('provisional').hidden = !p.provisional;
        renderEnds(p);
    }

    let timer, seq = 0;
    async function refresh() {
        const id = ++seq;
        const params = new URLSearchParams();
        for (const [k, v] of new FormData(form)) if (k.startsWith('Input.') && v !== '') params.append(k.slice(6), v);
        try {
            const res = await fetch(`?handler=Preview&${params}`, { headers: { Accept: 'application/json' } });
            if (id !== seq) return; // a newer request is on its way
            if (!res.ok) throw new Error(res.status);
            const p = await res.json();
            errors.hidden = p.ok;
            table.style.opacity = p.ok ? '' : '.45';
            if (p.ok) render(p); else errors.textContent = p.errors.join(' ');
        } catch {
            if (id !== seq) return;
            errors.hidden = false;
            errors.textContent = 'Δεν ήταν δυνατός ο υπολογισμός. Ελέγξτε τη σύνδεση ή ανανεώστε τη σελίδα.';
        }
    }

    form.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(refresh, 300); });
    renderEnds(JSON.parse(document.getElementById('initial-plan').textContent));
})();

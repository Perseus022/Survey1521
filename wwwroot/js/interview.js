// Interview form: routing (show/hide questions), validation, submit, and reset for the next call.
(function () {
    'use strict';

    const form = document.getElementById('interview');
    const questions = Array.from(form.querySelectorAll('.q'));
    const sections = Array.from(form.querySelectorAll('.section'));
    const submitBtn = document.getElementById('btn-submit');
    const flash = document.getElementById('flash');
    const formErrors = document.getElementById('form-errors');
    const SCREENER = 'S1';

    let submissionKey = newKey();
    let dirty = false;
    let busy = false;

    // crypto.randomUUID is only available on HTTPS; getRandomValues works on plain HTTP too.
    function newKey() {
        const b = crypto.getRandomValues(new Uint8Array(16));
        b[6] = (b[6] & 0x0f) | 0x40;
        b[8] = (b[8] & 0x3f) | 0x80;
        const h = Array.from(b, x => x.toString(16).padStart(2, '0')).join('');
        return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
    }

    function singleValue(variable) {
        const checked = form.querySelector(`input[name="${variable}"]:checked`);
        return checked ? checked.value : null;
    }

    function screenerValue() { return singleValue(SCREENER); }

    function isApplicable(q) {
        if (q.dataset.var === SCREENER) return true;
        if (screenerValue() !== '1') return false;
        const showVar = q.dataset.showVar;
        if (!showVar) return true;
        const value = singleValue(showVar);
        return value !== null && q.dataset.showValues.split(',').includes(value);
    }

    function clearQuestion(q) {
        q.querySelectorAll('input[type=radio], input[type=checkbox]').forEach(i => { i.checked = false; });
        q.querySelectorAll('input[type=text], textarea').forEach(i => { i.value = ''; });
    }

    // Re-evaluate routing. Questions only depend on earlier ones, so one pass in order is enough.
    function applyRouting() {
        for (const q of questions) {
            const show = isApplicable(q);
            if (!show && !q.hidden) clearQuestion(q);
            q.hidden = !show;
            if (!show) q.classList.remove('missing');

            const other = q.querySelector('.other-text');
            if (other) {
                const needs = !!q.querySelector('input[data-needs-text="true"]:checked');
                other.hidden = !needs;
                if (!needs) other.value = '';
            }
        }
        for (const s of sections) {
            s.hidden = s.dataset.screener !== 'true' && !Array.from(s.querySelectorAll('.q')).some(q => !q.hidden);
        }
        updateSubmitButton();
    }

    // Applicable questions still without a valid answer.
    function unanswered() {
        return questions.filter(q => !q.hidden && answered(q, false));
    }

    // Orange "partial" button for as long as the interview is not finished.
    function updateSubmitButton() {
        const screenedOut = screenerValue() === '2';
        const partial = !screenedOut && unanswered().length > 0;
        submitBtn.textContent = screenedOut ? 'Καταχώρηση: μη επιλέξιμος – τέλος συνέντευξης'
            : partial ? 'Υποβολή ημιτελούς συνέντευξης' : 'Υποβολή συνέντευξης';
        submitBtn.classList.toggle('warn', screenedOut || partial);
    }

    function answered(q, mark = true) {
        const name = q.dataset.var;
        switch (q.dataset.type) {
            case 'Single': {
                if (!singleValue(name)) return 'Δεν έχει απαντηθεί';
                const other = q.querySelector('.other-text');
                if (other && !other.hidden && !other.value.trim()) return 'Συμπληρώστε το «Άλλο»';
                return null;
            }
            case 'Multi':
                return form.querySelector(`input[name="${name}"]:checked`) ? null : 'Επιλέξτε τουλάχιστον μία απάντηση';
            case 'Grid': {
                const missing = Array.from(q.querySelectorAll('tr[data-item]'))
                    .filter(tr => !tr.querySelector('input:checked'));
                if (mark) q.querySelectorAll('tr[data-item]').forEach(tr => tr.classList.toggle('missing-row', missing.includes(tr)));
                return missing.length ? `Λείπουν ${missing.length} απαντήσεις` : null;
            }
            case 'Open':
                return q.dataset.required === 'true' && !q.querySelector('textarea').value.trim() ? 'Δεν έχει απαντηθεί' : null;
        }
        return null;
    }

    function validate() {
        let first = null;
        for (const q of questions) {
            const err = q.hidden ? null : answered(q);
            q.classList.toggle('missing', !!err);
            q.querySelector('.q-error').textContent = err || '';
            if (err && !first) first = q;
        }
        return first;
    }

    function collect() {
        const answers = {};
        for (const el of form.elements) {
            if (!el.name || el.closest('.q')?.hidden || el.hidden) continue;
            if ((el.type === 'radio' || el.type === 'checkbox') && !el.checked) continue;
            const v = (el.value || '').trim();
            if (!v) continue;
            (answers[el.name] ||= []).push(v);
        }
        return answers;
    }

    // Modal warning before a partial save. Resolves true only for "Αποθήκευση ως ημιτελής".
    function askPartial(missing) {
        const dialog = document.getElementById('partial-dialog');
        const n = missing.length;
        dialog.querySelector('#partial-text').textContent =
            `${n === 1 ? 'Μία ερώτηση δεν έχει' : n + ' ερωτήσεις δεν έχουν'} απαντηθεί (σημειώνονται με κόκκινο στη φόρμα):`;
        const list = dialog.querySelector('#partial-list');
        list.replaceChildren(...missing.map(q => {
            const li = document.createElement('li');
            li.textContent = `${q.dataset.label} – ${q.querySelector('.q-text').textContent.trim()}`;
            return li;
        }));
        return new Promise(resolve => {
            const done = answer => {
                dialog.removeEventListener('close', onClose);
                dialog.querySelectorAll('[data-answer]').forEach(b => { b.onclick = null; });
                if (dialog.open) dialog.close();
                resolve(answer);
            };
            const onClose = () => done(false); // Esc
            dialog.addEventListener('close', onClose);
            dialog.querySelectorAll('[data-answer]').forEach(b => { b.onclick = () => done(b.dataset.answer === 'yes'); });
            dialog.showModal();
            dialog.querySelector('[data-answer="no"]').focus();
        });
    }

    function showFlash(text, kind) {
        flash.textContent = text;
        flash.className = 'flash ' + kind;
        flash.hidden = false;
    }

    function updateToday(data) {
        document.getElementById('today-completed').textContent = data.todayCompleted;
        document.getElementById('today-screened').textContent = data.todayScreenedOut;
        document.getElementById('today-calls').textContent = data.todayCalls;
        document.getElementById('today-answered').textContent =
            data.todayCalls ? Math.round(100 * data.todayAnswered / data.todayCalls) : '—';
    }

    async function errorMessage(res) {
        if (res.status === 401)
            return 'Η σύνδεσή σας έληξε. Τίποτα ΔΕΝ αποθηκεύτηκε. Ανοίξτε τη σελίδα σύνδεσης σε νέα καρτέλα, συνδεθείτε, και δοκιμάστε ξανά εδώ.';
        if (res.status === 400) {
            const body = await res.json().catch(() => ({}));
            return body.errors ? 'Δεν αποθηκεύτηκε: ' + body.errors.join(' ') : (body.detail || 'Δεν αποθηκεύτηκε.');
        }
        return `Δεν αποθηκεύτηκε (σφάλμα διακομιστή ${res.status}). Δοκιμάστε ξανά.`;
    }

    function post(body) {
        return fetch('/api/interviews', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': form.dataset.token },
            body: JSON.stringify(body),
            credentials: 'same-origin',
        });
    }

    function resetForm() {
        form.reset();
        questions.forEach(q => { q.classList.remove('missing'); q.querySelector('.q-error').textContent = ''; });
        form.querySelectorAll('.missing-row').forEach(r => r.classList.remove('missing-row'));
        formErrors.hidden = true;
        submissionKey = newKey();
        dirty = false;
        applyRouting();
        window.scrollTo({ top: 0 });
        form.querySelector(`input[name="${SCREENER}"]`).focus({ preventScroll: true });
    }

    form.addEventListener('change', e => {
        const t = e.target;
        dirty = true;
        // "ΔΓ/ΔΑ" in a multiple-choice question cannot be combined with other answers.
        if (t.type === 'checkbox' && t.checked) {
            const group = form.querySelectorAll(`input[name="${t.name}"]`);
            if (t.dataset.exclusive === 'true') group.forEach(i => { if (i !== t) i.checked = false; });
            else group.forEach(i => { if (i.dataset.exclusive === 'true') i.checked = false; });
        }
        applyRouting();
        const q = t.closest('.q');
        if (q && q.classList.contains('missing') && !answered(q)) {
            q.classList.remove('missing');
            q.querySelector('.q-error').textContent = '';
        }
        if (!formErrors.hidden && !form.querySelector('.q.missing')) formErrors.hidden = true;
    });
    form.addEventListener('input', () => { dirty = true; updateSubmitButton(); });

    form.addEventListener('submit', async e => {
        e.preventDefault();
        if (busy) return;
        formErrors.hidden = true;

        const firstMissing = validate();
        let partial = false;
        if (firstMissing) {
            firstMissing.scrollIntoView({ behavior: 'smooth', block: 'center' });
            if (!screenerValue()) {
                formErrors.textContent = 'Απαντήστε πρώτα την ερώτηση S1.';
                formErrors.hidden = false;
                return;
            }
            const missing = unanswered();
            formErrors.textContent = `Η συνέντευξη δεν έχει ολοκληρωθεί: ${missing.length} ${missing.length === 1 ? 'ερώτηση' : 'ερωτήσεις'} χωρίς απάντηση (σημειώνονται με κόκκινο).`;
            formErrors.hidden = false;
            busy = true; // no second submit while the warning is open
            const save = await askPartial(missing);
            busy = false;
            if (!save) { firstMissing.scrollIntoView({ behavior: 'smooth', block: 'center' }); return; }
            partial = true;
        }

        busy = true;
        submitBtn.disabled = true;
        const original = submitBtn.textContent;
        submitBtn.textContent = 'Αποθήκευση…';
        try {
            const res = await post({ submissionKey, answers: collect(), partial });

            if (res.ok) {
                const data = await res.json();
                updateToday(data);
                resetForm();
                showFlash(data.status === 'ScreenedOut'
                    ? `Καταχωρήθηκε ως μη επιλέξιμος (#${data.id}). Η φόρμα είναι έτοιμη για την επόμενη κλήση.`
                    : data.status === 'Interrupted'
                    ? `Η ημιτελής συνέντευξη #${data.id} αποθηκεύτηκε με τις απαντήσεις που δόθηκαν. Η φόρμα είναι έτοιμη για την επόμενη κλήση.`
                    : `Η συνέντευξη #${data.id} αποθηκεύτηκε. Η φόρμα είναι έτοιμη για την επόμενη κλήση.`, 'ok');
                return;
            }

            formErrors.textContent = (await errorMessage(res)) + ' Οι απαντήσεις παραμένουν στη φόρμα.';
            formErrors.hidden = false;
        } catch {
            formErrors.textContent = 'Δεν υπάρχει σύνδεση με τον διακομιστή. Οι απαντήσεις παραμένουν στη φόρμα – δοκιμάστε ξανά σε λίγο.';
            formErrors.hidden = false;
        } finally {
            busy = false;
            submitBtn.disabled = false;
            if (submitBtn.textContent === 'Αποθήκευση…') submitBtn.textContent = original;
        }
    });

    // A call that did not become an interview: one click records its outcome and clears the form.
    document.querySelectorAll('[data-outcome]').forEach(btn => btn.addEventListener('click', async () => {
        if (busy) return;
        const label = btn.textContent.trim();
        if (dirty && !confirm(`Η φόρμα έχει απαντήσεις, που ΔΕΝ θα αποθηκευτούν.\n(Για να κρατηθούν, πατήστε «Ακύρωση» και μετά «Υποβολή ημιτελούς συνέντευξης».)\n\nΝα καταχωρηθεί η κλήση ως «${label}» χωρίς τις απαντήσεις;`)) return;
        busy = true;
        const buttons = document.querySelectorAll('[data-outcome], #btn-submit');
        buttons.forEach(b => { b.disabled = true; });
        try {
            const res = await post({ submissionKey, outcome: Number(btn.dataset.outcome) });
            if (!res.ok) { showFlash(await errorMessage(res), 'error'); return; }
            const data = await res.json();
            updateToday(data);
            resetForm();
            showFlash(`Η κλήση καταχωρήθηκε: ${data.label} (#${data.id}). Έτοιμο για την επόμενη κλήση.`, 'ok');
        } catch {
            showFlash('Δεν υπάρχει σύνδεση με τον διακομιστή. Η κλήση δεν καταχωρήθηκε – δοκιμάστε ξανά σε λίγο.', 'error');
        } finally {
            busy = false;
            buttons.forEach(b => { b.disabled = false; });
        }
    }));

    document.getElementById('btn-clear').addEventListener('click', () => {
        if (!dirty || confirm('Να διαγραφούν όλες οι απαντήσεις της φόρμας;')) {
            resetForm();
            flash.hidden = true;
        }
    });

    window.addEventListener('beforeunload', e => {
        if (dirty) { e.preventDefault(); e.returnValue = ''; }
    });

    applyRouting();
})();

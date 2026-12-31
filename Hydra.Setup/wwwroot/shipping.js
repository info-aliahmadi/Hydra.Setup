const form = document.querySelector('#shipping');
const fields = form.elements;
const result = form.querySelector('#result');
const currency = fields.currency.value;
const cents = ['USD', 'EUR'].includes(currency);
const step = cents ? 0.01 : 1;
const format = new Intl.NumberFormat('en', {minimumFractionDigits: cents ? 2 : 0, maximumFractionDigits: cents ? 2 : 0});
const money = amount => format.format(amount) + ' ' + currency;

function feedback(message, ok) {
    result.hidden = false;
    result.textContent = message;
    result.className = 'result ' + (ok ? 'ok' : 'issue');
}

// Calculate illustrative subtotals around the exact boundary. Checkout always recalculates on the server.
function preview() {
    const fixed = fields.policy.value === 'FixedRate';
    const limited = fixed && fields.thresholdEnabled.checked;
    form.querySelector('#rates').hidden = !fixed;
    form.querySelector('#threshold-field').hidden = !limited;
    for (const input of [fields.cost, fields.threshold]) {
        input.min = input.step = String(step);
        input.required = input === fields.cost ? fixed : limited;
        input.disabled = !input.required;
    }
    const fee = fixed ? fields.cost.valueAsNumber : 0;
    const threshold = limited ? fields.threshold.valueAsNumber : null;
    const rows = form.querySelector('#examples');
    rows.replaceChildren();
    const policy = form.querySelector('#preview-policy');
    const note = form.querySelector('#preview-note');
    if (!form.checkValidity()) {
        policy.textContent = 'Enter valid amounts to see delivery fees.';
        note.textContent = cents ? 'Use up to two decimal places.' : 'Use whole amounts.';
        return;
    }
    policy.textContent = !fixed ? 'Free on every order' : limited ? 'Free from ' + money(threshold) : 'Same fee on every order';
    const base = threshold ?? (currency === 'IRT' ? 2000000 : 100);
    const examples = [0.25, 0.5, 1, 1.5].map(factor => Math.max(step, Math.round(base * factor / step) * step));
    for (const subtotal of new Set(examples)) {
        const row = rows.insertRow();
        row.insertCell().textContent = money(subtotal);
        const price = row.insertCell();
        const free = !fixed || (limited && Math.round(subtotal / step) >= Math.round(threshold / step));
        price.textContent = free ? 'Free' : money(fee);
        if (free) price.className = 'free';
    }
    note.textContent = fixed ? fields.paymentMode.selectedOptions[0].textContent + ' when a fee applies.' : 'No delivery fee is collected.';
}

async function request(action) {
    const response = await fetch('/install/shipping/' + action, {method: 'POST', body: new FormData(form)});
    if (!response.ok) throw new Error();
    return response.json();
}

async function save(next, skip = false) {
    if (form.inert) return;
    const back = next?.endsWith('/variants');
    if (!skip && !back && !form.reportValidity()) return;
    form.inert = true;
    try {
        const check = await request(skip ? 'skip' : back ? 'draft' : 'save');
        feedback(check.value, check.ready);
        if (next && check.ready) location.assign(next);
    } catch {
        feedback('Could not save shipping settings. Check the setup session and try again.', false);
    } finally { form.inert = false; }
}

form.oninput = () => { result.hidden = true; preview(); };
form.onsubmit = event => { event.preventDefault(); save(); };
for (const link of form.querySelectorAll('a')) {
    link.onclick = event => {
        event.preventDefault();
        save(link.href, link.classList.contains('skip'));
    };
}
try {
    const {draft, changed} = await request('read');
    for (const name of ['policy', 'cost', 'threshold', 'paymentMode']) fields[name].value = draft[name];
    fields.thresholdEnabled.checked = draft.thresholdEnabled;
    preview();
    if (changed) feedback('Shop currency changed. Review the new amounts and save again.', false);
    form.inert = false;
} catch {
    feedback('Could not load shipping settings. Refresh or reopen your setup session.', false);
}

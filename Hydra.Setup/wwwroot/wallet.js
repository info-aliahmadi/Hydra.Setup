const form = document.querySelector('#wallet');
const fields = form.elements;
const result = form.querySelector('#result');
let terms;

function feedback(message, ok) {
    result.hidden = false;
    result.textContent = message;
    result.className = 'result ' + (ok ? 'ok' : 'issue');
}

// Inactive toggles are omitted from FormData. Preserve typed amounts for back navigation.
function preview() {
    function allow(name, available) {
        fields[name].disabled = !available;
        if (!available) fields[name].checked = false;
        return fields[name].checked;
    }
    // The wizard and dashboard store zero months for cards without an expiry date.
    fields.months.readOnly = fields.neverExpires.checked;
    fields.months.value = fields.neverExpires.checked ? '0' : fields.months.value === '0' ? '24' : fields.months.value;
    const wallet = fields.enabled.checked;
    const online = wallet && !!terms.provider;
    allow('partial', allow('checkout', online));
    allow('topUp', online);
    allow('withdrawal', wallet && terms.currency === 'IRT');
    const redeem = allow('redeem', allow('cards', wallet));
    const purchase = allow('purchase', online && redeem);
    allow('email', purchase && terms.smtp);
    for (const section of form.querySelectorAll('[data-range]'))
        section.hidden = !fields[section.dataset.range].checked;
}

async function request(action) {
    const response = await fetch('/install/wallet/' + action, {method: 'POST', body: new FormData(form)});
    if (!response.ok) throw new Error();
    return response.json();
}

async function save(next, skip = false) {
    if (form.inert) return;
    const back = next?.endsWith('/payment');
    if (!skip && !back && !form.reportValidity()) return;
    form.inert = true;
    try {
        const check = await request(skip ? 'skip' : back ? 'draft' : 'save');
        feedback(check.value, check.ready);
        if (next && check.ready) location.assign(next);
    } catch {
        feedback('Could not save wallet settings. Check the setup session and try again.', false);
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
    const data = await request('read');
    terms = data.terms;
    for (const [name, value] of Object.entries(data.draft)) {
        if (typeof value === 'object') {
            fields[name].checked = value.enabled;
            fields[name + 'Minimum'].value = value.minimum;
            fields[name + 'Maximum'].value = value.maximum;
            fields[name + 'Presets'].value = value.presets;
        } else if (typeof value === 'boolean' && fields[name]) fields[name].checked = value;
    }
    fields.months.value = data.draft.months;
    fields.neverExpires.checked = data.draft.months === "0";
    fields.currency.value = terms.currency;
    preview();
    if (data.changed) feedback('Shop currency changed. Review amounts and save again.', false);
    form.inert = false;
} catch {
    feedback('Could not load wallet settings. Refresh or reopen your setup session.', false);
}

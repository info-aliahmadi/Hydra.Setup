const form = document.querySelector('#payment');
const result = form.querySelector('#result');
const verification = form.querySelector('#verification');
const fields = form.elements;

// Keep inactive fields in the draft so switching providers preserves entered credentials.
function sync() {
    const online = fields.paymentMethod.value === 'Online';
    form.querySelector('#provider-field').hidden = !online;
    fields.provider.disabled = !online;
    for (const id of ['PayPal', 'Zarinpal']) {
        form.querySelector('#' + id).hidden = !online || fields.provider.value !== id;
    }
}

function show(target, message, ready) {
    target.textContent = message;
    target.className = 'result ' + (ready === undefined ? 'summary' : ready ? 'ok' : 'issue');
    target.hidden = false;
}

async function request(action) {
    const response = await fetch('/install/payment/' + action, {method: 'POST', body: new FormData(form)});
    if (!response.ok) throw new Error();
    return response.status === 204 ? null : response.json();
}

async function run(action, next) {
    if (form.inert) return;
    const test = action === 'test';
    const target = test ? verification : result;
    form.inert = true;
    show(target, test ? 'Checking PayPal credentials…' : 'Saving…');
    try {
        const response = await request(action);
        if (response) show(target, response.value, response.ready);
        if (next && (!response || response.ready)) location.assign(next);
    } catch {
        show(target, 'Request failed. Check your setup session and connection.', false);
    } finally { form.inert = false; }
}

// Hide stale validation feedback as soon as the user edits the form.
form.oninput = () => {
    verification.hidden = result.hidden = true;
    sync();
};
form.onsubmit = event => { event.preventDefault(); run('save'); };
form.querySelector('#test').onclick = () => run('test');
for (const link of form.querySelectorAll('.actions a')) {
    link.onclick = event => {
        event.preventDefault();
        run(link.classList.contains('skip') ? 'skip' : link.pathname.endsWith('/wallet') ? 'save' : 'draft', link.href);
    };
}
try {
    const {draft, verified} = await request('read');
    if (draft) {
        // The draft stores the method separately from the processor and its credentials.
        fields.paymentMethod.value = draft.method;
        for (const key of ['provider','mode','clientId','clientSecret','merchantId','zarinpalMode'])
            fields[key].value = draft[key] ?? '';
        if (verified) show(verification, 'PayPal credentials verified for this environment.', true);
    }
    sync();
    form.inert = false;
} catch {
    show(result, 'Could not load preferences. Refresh or reopen your setup session.', false);
}

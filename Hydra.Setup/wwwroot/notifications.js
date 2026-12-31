const form = document.querySelector('#notifications');
const cards = [...form.querySelectorAll('.channel')];
const summary = form.querySelector('#result');
const smtp = form.querySelector('#smtp');
const imap = form.querySelector('#imap');
const shared = imap.querySelector('[name=shared]');
const enabled = card => card.querySelector('[name=enabled]').checked;
const fields = card => [...card.querySelectorAll('[name]')];
const status = card => card.querySelector('.result');

function draft() {
    return Object.fromEntries(cards.map(card => [card.id, Object.fromEntries(fields(card).map(field =>
        [field.name, field.type === 'checkbox' ? field.checked :
            ['password', 'token'].includes(field.name) ? field.value : field.value.trim()]))]));
}

function display(element, text, ready) {
    element.hidden = false;
    element.textContent = text;
    element.className = 'result ' + (ready === undefined ? 'summary' : ready ? 'ok' : 'issue');
}

function sync() {
    for (const card of cards) {
        const panel = card.querySelector('fieldset');
        panel.hidden = panel.disabled = !enabled(card);
    }
    if (!enabled(smtp)) shared.checked = false;
    shared.disabled = !enabled(smtp);
    shared.closest('label').hidden = !enabled(smtp);
    for (const field of imap.querySelectorAll('[name=username], [name=password]')) {
        field.disabled = shared.checked;
        field.parentElement.hidden = shared.checked;
    }
}

async function request(action, card, recipient) {
    const body = new FormData();
    body.set('__RequestVerificationToken', form.elements.__RequestVerificationToken.value);
    if (action !== 'read') body.set('draft', JSON.stringify(draft()));
    if (card) body.set('channel', card.id);
    if (recipient) body.set('recipient', recipient);
    const response = await fetch('/install/notifications/' + action, {method: 'POST', body});
    if (!response.ok) throw new Error();
    return response.status === 204 ? null : response.json();
}

function valid(card) {
    return fields(card).every(field => field.reportValidity());
}

async function run(action, card, next) {
    if (form.inert) return;
    if (card && !valid(card)) return;
    if (action === 'save' && !cards.every(valid)) return;
    const target = card ? status(card) : summary;
    let recipient;
    if (action === 'send') {
        const input = card.querySelector('[data-recipient]');
        recipient = input.value.trim();
        input.setCustomValidity(recipient ? '' : 'Enter a test recipient.');
        if (!input.reportValidity()) return;
        const message = card.id === 'sms' ? 'Send a real test SMS to ' + recipient + '? Twilio charges may apply.'
            : 'Send a real test email to ' + recipient + '?';
        if (!confirm(message)) return;
    }
    form.inert = true;
    display(target, action === 'test' ? 'Checking connection…' : action === 'send' ? 'Sending test message…' : 'Saving…');
    try {
        const result = await request(action, card, recipient);
        if (result) {
            display(target, result.value, result.ready);
            if (!result.ready && !card) {
                const invalid = cards.find(c => c.id === result.name);
                if (invalid) {
                    display(status(invalid), result.value, false);
                    invalid.scrollIntoView({block: 'center'});
                }
            }
        }
        if (next && (!result || result.ready)) location.assign(next);
    } catch {
        display(target, 'Request failed. Check your setup session and connection.' +
            (recipient ? ' Verify delivery before retrying.' : ''), false);
    } finally { form.inert = false; }
}

for (const card of cards) {
    card.oninput = event => {
        const input = event.target;
        if (!input.name) {
            input.setCustomValidity('');
            status(card).hidden = true;
            return;
        }
        if (input.name === 'security') {
            const tls = input.value === 'StartTls';
            card.querySelector('[name=port]').value = card === smtp ? (tls ? 587 : 465) : (tls ? 143 : 993);
        }
        summary.hidden = status(card).hidden = true;
        if (card === smtp && shared.checked && ['username','password','enabled'].includes(input.name))
            status(imap).hidden = true;
        sync();
    };
    card.querySelector('.probe').onclick = () => run('test', card);
    const send = card.querySelector('.send');
    if (send) send.onclick = () => run('send', card);
}
form.noValidate = true;
form.onsubmit = event => { event.preventDefault(); run('save'); };
for (const link of form.querySelectorAll('.actions a')) {
    link.onclick = event => {
        event.preventDefault();
        run(link.classList.contains('skip') ? 'skip' : link.pathname.endsWith('/payment') ? 'save' : 'draft', null, link.href);
    };
}
try {
    const {draft: saved, verified} = await request('read');
    if (saved) {
        for (const card of cards) {
            for (const field of fields(card)) {
                const value = saved[card.id][field.name];
                if (field.type === 'checkbox') field.checked = value;
                else field.value = value ?? '';
            }
            if (verified.includes(card.id)) display(status(card), 'Connection verified for these settings.', true);
        }
    }
    sync();
    form.inert = false;
} catch {
    display(summary, 'Could not load preferences. Refresh or reopen your setup session.', false);
}

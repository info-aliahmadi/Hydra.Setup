const admin = document.querySelector('#administrator');
const submit = admin.querySelector('[type=submit]');
const result = admin.querySelector('#result');
admin.oninput = () => result.hidden = true;
admin.onsubmit = async event => {
    event.preventDefault();
    if (submit.disabled) return;
    const body = new FormData(admin);
    const next = admin.dataset.next;
    delete admin.dataset.next;
    admin.inert = true;
    submit.textContent = 'Saving…';
    try {
        const response = await fetch(admin.action, {method: 'POST', body});
        if (!response.ok) throw new Error();
        const check = await response.json();
        if (check.ready && next) location.assign(next);
        result.className = check.ready ? 'result ok' : 'result issue';
        result.textContent = check.value;
    } catch {
        result.className = 'result issue';
        result.textContent = 'Unable to save. Check your setup session and try again.';
    } finally {
        result.hidden = false;
        submit.textContent = 'Save administrator';
        admin.inert = false;
    }
};
submit.disabled = false;

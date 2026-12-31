const form = document.querySelector('#database');
const submit = form.querySelector('[type=submit]');
const result = form.querySelector('#result');
let revision = 0;

form.oninput = () => {
    revision++;
    result.hidden = true;
};
form.onsubmit = async event => {
    event.preventDefault();
    if (submit.disabled) return;
    const tested = revision;
    submit.disabled = true;
    submit.textContent = 'Testing…';
    result.hidden = true;
    try {
        const response = await fetch(form.action, {method: 'POST', body: new FormData(form)});
        if (!response.ok) throw new Error();
        const check = await response.json();
        result.className = check.ready ? 'result ok' : 'result issue';
        result.textContent = check.value;
    } catch {
        result.className = 'result issue';
        result.textContent = 'Test unavailable. Check your connection and setup session.';
    } finally {
        result.hidden = tested !== revision;
        submit.textContent = 'Test connection';
        submit.disabled = false;
    }
};
submit.disabled = false;

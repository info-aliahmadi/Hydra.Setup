// Read the current stage without holding a browser connection open during migrations.
const rows = [...document.querySelectorAll('.run-steps li')];
const labels = document.querySelector('#step-labels').dataset;
async function refresh() {
    try {
        const response = await fetch('/install/progress/status', {cache: 'no-store'});
        if (response.status === 401) return location.replace('/install/');
        if (!response.ok) throw new Error();
        const state = await response.json();
        if (!state.running) return location.reload();
        document.querySelector('#reconnect').hidden = true;
        const percent = Math.floor(100 * state.step / rows.length);
        document.querySelector('#meter').value = percent;
        document.querySelector('#percentage').textContent = percent + '%';
        rows.forEach((row,index) => {
            if (index > state.step) return;
            const done = index < state.step;
            row.dataset.state = done ? 'Done' : 'Working';
            row.querySelector('small').textContent = done ? labels.done : labels.working;
            if (done) row.querySelector('span').textContent = '✓';
        });
    } catch {
        document.querySelector('#reconnect').hidden = false;
    }
    setTimeout(refresh, 800);
}
refresh();

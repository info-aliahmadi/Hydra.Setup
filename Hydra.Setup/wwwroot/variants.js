import {attribute, displays, flags, normalize, templates} from './variants/catalog.js';
import {editAttribute} from './variants/editor.js';
import {createPreview} from './variants/preview.js';
import {requestDraft} from './variants/drafts.js';

const form = document.querySelector('#variants');
const preset = form.querySelector('#preset');
const list = form.querySelector('#options');
const result = form.querySelector('#result');
const preview = createPreview(form.querySelector('#preview'));
let types = [];
let template = 'Clothing';
let saved = false;
let customized = false;

function message(text, ok = false) {
    result.className = ok ? 'result ok' : 'result issue';
    result.textContent = text;
    result.hidden = false;
}
function changed() {
    customized = true;
    saved = false;
    result.hidden = true;
    preview(types);
}
function move(from, to) {
    if (from === to || to < 0 || to >= types.length) return;
    types.splice(to, 0, types.splice(from, 1)[0]);
    changed();
    render();
    list.rows[to].querySelector('.handle').focus();
}
function edit(index) {
    const source = types[index];
    editAttribute(source ?? attribute(), types.filter(t => t !== source), !source, updated => {
        types[index] = updated;
        changed();
        render();
    });
}
function control(text, label, action) {
    const button = document.createElement('button');
    button.type = 'button';
    button.title = button.ariaLabel = label;
    button.textContent = text;
    button.onclick = action;
    return button;
}
let dragging = null;
function render() {
    list.replaceChildren();
    form.querySelector('#add').disabled = types.length >= 50;
    if (!types.length) {
        const empty = list.insertRow().insertCell();
        empty.colSpan = 6;
        empty.textContent = 'Add your first attribute or continue without variants.';
    }
    types.forEach((type, index) => {
        const row = list.insertRow();
        const name = type.DisplayName;
        const handle = control('⠿', 'Reorder ' + name, () => handle.focus());
        handle.className = 'handle';
        handle.draggable = true;
        handle.onkeydown = event => {
            if (!['ArrowUp', 'ArrowDown'].includes(event.key)) return;
            event.preventDefault();
            move(index, index + (event.key === 'ArrowUp' ? -1 : 1));
        };
        handle.ondragstart = event => {
            dragging = index;
            event.dataTransfer.setData('text/plain', String(index));
        };
        handle.ondragend = () => { dragging = null; row.classList.remove('target'); };
        row.ondragover = event => {
            if (dragging === null) return;
            event.preventDefault();
            row.classList.add('target');
        };
        row.ondragleave = () => row.classList.remove('target');
        row.ondrop = event => {
            event.preventDefault();
            row.classList.remove('target');
            if (dragging !== null) move(dragging, index);
            dragging = null;
        };
        const label = control(name, 'Edit ' + name, () => edit(index));
        label.className = 'name';
        row.insertCell().append(handle, label);
        for (const [key, title] of Object.entries(flags)) {
            const box = document.createElement('input');
            box.type = 'checkbox';
            box.checked = type[key];
            box.ariaLabel = name + ' ' + title;
            box.onchange = () => {
                type[key] = box.checked;
                changed();
            };
            const cell = row.insertCell();
            cell.dataset.label = title;
            cell.append(box);
        }
        row.insertCell().textContent = displays[type.DisplayType - 1];
        row.insertCell().append(control('✎', 'Configure ' + name, () => edit(index)),
            control('×', 'Remove ' + name, () => {
                if (!confirm('Remove ' + name + ' and its starting values?')) return;
                types.splice(index, 1);
                changed();
                render();
            }));
    });
}
function useTemplate() {
    if (customized && !confirm('Replace the current attributes and values with this template?')) {
        preset.value = template;
        return;
    }
    template = preset.value;
    types = structuredClone(templates[template]);
    changed();
    customized = false;
    render();
}
async function save(commit, next) {
    form.inert = true;
    try {
        await requestDraft(form, {Template: template, Types: normalize(types), Saved: commit});
        saved = commit;
        if (next) location.assign(next);
        else message('Variant configuration saved for this setup session.', true);
    } catch {
        message('Could not save your configuration. Check your setup session and try again.');
    } finally { form.inert = false; }
}

for (const name of Object.keys(templates)) preset.add(new Option(name, name));
preset.onchange = useTemplate;
form.querySelector('#add').onclick = () => edit(types.length);
form.onsubmit = event => { event.preventDefault(); save(true); };
for (const link of form.querySelectorAll('.actions a')) {
    link.onclick = event => {
        event.preventDefault();
        save(saved || link.pathname.endsWith('/shipping'), link.href);
    };
}
try {
    const draft = await requestDraft(form);
    if (draft) {
        preset.value = template = draft.Template;
        types = draft.Types.sort((a,b) => a.DisplayOrder - b.DisplayOrder);
        saved = draft.Saved;
        customized = true;
        render();
        preview(types);
    } else useTemplate();
    form.inert = false;
} catch {
    form.inert = false;
    form.querySelectorAll('button,select').forEach(element => element.disabled = true);
    form.querySelectorAll('a').forEach(link => link.onclick = null);
    message('Could not restore your draft. Refresh this page or check your setup session.');
}

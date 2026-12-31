import {displays, flags} from './catalog.js';

export function editAttribute(source, others, isNew, commit) {
    const dialog = document.querySelector('#editor');
    const form = dialog.querySelector('form');
    const fields = form.elements;
    const value = fields.value;
    const values = [...source.Values];
    const colors = new Map(Object.entries(source.Colors ?? {}));
    dialog.querySelector('h2').textContent = isNew ? 'Add attribute' : 'Edit attribute';
    form.reset();
    fields.DisplayType.replaceChildren(...displays.map((title, i) => new Option(title, i + 1)));
    for (const key of ['DisplayName', 'Key', 'DisplayType']) fields[key].value = source[key];
    for (const key of Object.keys(flags)) fields[key].checked = source[key];
    for (const field of [fields.Key, fields.DisplayName, value]) {
        field.setCustomValidity('');
        field.oninput = () => field.setCustomValidity('');
    }
    function invalid(field, message) {
        field.setCustomValidity(message);
        field.reportValidity();
        return false;
    }
    function render() {
        const display = Number(fields.DisplayType.value);
        dialog.querySelector('#hint').textContent = display === 3 ? 'Select each swatch to change its color.' :
            display === 4 ? 'The preview uses placeholders. Assign product images in the dashboard.' :
            'Optional. You can also add values later in the dashboard.';
        const chips = dialog.querySelector('#chips');
        chips.replaceChildren();
        for (const name of values) {
            const chip = document.createElement('span');
            if (display === 3) {
                const picker = document.createElement('input');
                picker.type = 'color';
                picker.ariaLabel = 'Color for ' + name;
                picker.value = colors.get(name) ?? '#6542ed';
                colors.set(name, picker.value);
                picker.oninput = () => colors.set(name, picker.value);
                chip.append(picker);
            }
            const remove = document.createElement('button');
            remove.type = 'button';
            remove.ariaLabel = 'Remove ' + name;
            remove.textContent = '×';
            remove.onclick = () => {
                values.splice(values.indexOf(name), 1);
                colors.delete(name);
                value.setCustomValidity('');
                render();
                value.focus();
            };
            chip.append(name, remove);
            chips.append(chip);
        }
    }
    function append() {
        const name = value.value.trim();
        if (!name) return true;
        if (values.length >= 100) return invalid(value, 'Use up to 100 values.');
        if (values.some(v => v.toLowerCase() === name.toLowerCase()))
            return invalid(value, 'This value already exists.');
        values.push(name);
        value.value = '';
        render();
        value.focus();
        return true;
    }
    fields.DisplayType.onchange = render;
    fields.append.onclick = append;
    value.onkeydown = event => {
        if (event.key === 'Enter' && !event.isComposing) {
            event.preventDefault();
            append();
        }
    };
    fields.cancel.onclick = () => dialog.close();
    form.onsubmit = event => {
        event.preventDefault();
        if (!append()) return;
        const Key = fields.Key.value;
        const DisplayName = fields.DisplayName.value.trim();
        if (!DisplayName) return invalid(fields.DisplayName, 'Enter an attribute name.');
        if (others.some(t => t.Key === Key)) return invalid(fields.Key, 'This key is already in use.');
        const updated = {Key, DisplayName, Values: values, DisplayType: Number(fields.DisplayType.value),
            Colors: Object.fromEntries(colors)};
        for (const key of Object.keys(flags)) updated[key] = fields[key].checked;
        dialog.close();
        commit(updated);
    };
    render();
    dialog.showModal();
}

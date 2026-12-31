export function createPreview(root) {
    const choices = new Map();
    const selectors = root.querySelector('#selectors');
    const quantity = root.querySelector('output');
    const [minus, plus] = root.querySelectorAll('.purchase button');
    minus.onclick = () => quantity.value = Math.max(1, Number(quantity.value) - 1);
    plus.onclick = () => quantity.value = Number(quantity.value) + 1;

    return types => {
        selectors.replaceChildren();
        for (const type of types.filter(t => t.IsEnabled && t.IsVariant)) {
            const group = document.createElement('div');
            group.className = 'choices';
            const title = document.createElement('strong');
            title.textContent = type.DisplayName;
            group.append(title);
            selectors.append(group);
            const selected = choices.get(type.Key);
            const current = type.Values.includes(selected) ? selected : type.Values[0];
            if (!type.Values.length) {
                group.append('Add values to preview this option.');
            } else if (type.DisplayType === 1) {
                const select = document.createElement('select');
                select.ariaLabel = type.DisplayName;
                for (const name of type.Values) select.add(new Option(name, name, false, name === current));
                select.onchange = () => choices.set(type.Key, select.value);
                group.append(select);
            } else {
                const caption = document.createElement('span');
                for (const name of type.Values) {
                    const button = document.createElement('button');
                    button.type = 'button';
                    button.title = button.ariaLabel = name;
                    button.setAttribute('aria-pressed', String(current === name));
                    if (type.DisplayType === 3) {
                        button.className = 'swatch';
                        button.style.backgroundColor = type.Colors?.[name] ?? '#6542ed';
                    } else {
                        button.textContent = name;
                        if (type.DisplayType === 4) button.className = 'image-option';
                    }
                    button.onclick = () => {
                        choices.set(type.Key, name);
                        for (const b of group.querySelectorAll('button'))
                            b.setAttribute('aria-pressed', String(b === button));
                        caption.textContent = name;
                    };
                    group.append(button);
                }
                if (type.DisplayType === 3) {
                    caption.textContent = current;
                    group.append(caption);
                }
            }
        }
        if (!selectors.childElementCount) selectors.textContent = 'No variant selectors. Products can have a single SKU.';
    };
}

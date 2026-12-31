// Save partial input before wizard navigation without testing or applying it.
(async () => {
    const form = document.querySelector('#database, #shop, #administrator');
    const fields = [...form.elements].filter(field =>
        field.name && field.name !== '__RequestVerificationToken' && field.type !== 'file');
    const logo = form.elements.Logo;
    const status = form.querySelector('#result');

    async function request(action, draft) {
        const body = new FormData();
        body.set('__RequestVerificationToken', form.elements.__RequestVerificationToken.value);
        if (draft) body.set('draft', JSON.stringify(draft));
        const response = await fetch('/install/draft/' + form.id + '/' + action, {method: 'POST', body});
        if (!response.ok) throw new Error('Draft unavailable');
        return response.status === 204 ? null : response.json();
    }

    function error(message) {
        status.className = 'result issue';
        status.textContent = message;
        status.hidden = false;
    }

    form.inert = true;
    try {
        const draft = await request('read');
        if (draft) {
            for (const field of fields) {
                if (!(field.name in draft)) continue;
                if (field.type === 'checkbox') field.checked = draft[field.name];
                else field.value = draft[field.name];
            }
            if (form.id === 'administrator' && !('ConfirmPassword' in draft))
                form.elements.ConfirmPassword.value = form.elements.Password.value;
            if (logo && draft.upload) {
                const {data, name, type} = draft.upload;
                const bytes = Uint8Array.from(atob(data), c => c.charCodeAt(0));
                const transfer = new DataTransfer();
                transfer.items.add(new File([bytes], name, {type}));
                logo.files = transfer.files;
                logo.dispatchEvent(new Event('change'));
            } else if (logo && form.elements.RemoveLogo.value === 'yes') {
                form.querySelector('#remove').click();
            }
        }
    } catch {
        error('Could not restore this step. Check your setup session.');
    } finally {
        form.inert = false;
    }

    for (const link of form.querySelectorAll('.actions a')) {
        link.addEventListener('click', async event => {
            if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
            event.preventDefault();
            const forward = !link.classList.contains('secondary');
            if (forward && !form.reportValidity()) return;
            if (forward && form.id !== 'database') {
                // Use the same server-side validation and file handling as the Save button.
                if (form.querySelector('[type=submit]').disabled) return;
                form.dataset.next = link.href;
                form.requestSubmit();
                return;
            }
            form.inert = true;
            try {
                const draft = Object.fromEntries(fields.map(field =>
                    [field.name, field.type === 'checkbox' ? field.checked : field.value]));
                const file = logo?.files[0];
                if (file) {
                    const data = await new Promise((resolve, reject) => {
                        const reader = new FileReader();
                        reader.onload = () => resolve(reader.result.split(',')[1]);
                        reader.onerror = reject;
                        reader.readAsDataURL(file);
                    });
                    draft.upload = {data, name: file.name, type: file.type};
                }
                const check = await request(forward ? 'continue' : 'save', draft);
                if (forward && !check?.ready) return error(check?.value || 'Test the database connection first.');
                location.assign(link.href);
            } catch {
                error('Could not keep your changes. Check your setup session and try again.');
            } finally {
                form.inert = false;
            }
        });
    }
})();

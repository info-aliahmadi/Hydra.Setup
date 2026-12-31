const shop = document.querySelector('#shop');
const submit = shop.querySelector('[type=submit]');
const result = shop.querySelector('#result');
const image = shop.querySelector('#logo');
const remove = shop.querySelector('#remove');
const file = shop.elements.Logo;
let preview;
function message(value, ready = false) {
    result.textContent = value;
    result.className = ready ? 'result ok' : 'result issue';
    result.hidden = false;
}
shop.oninput = () => result.hidden = true;
file.onchange = () => {
    const upload = file.files[0];
    if (!upload) return;
    if (upload.size > 1048576 || !['image/jpeg', 'image/png'].includes(upload.type)) {
        file.value = '';
        return message('Choose a PNG or JPEG up to 1 MB.');
    }
    if (preview) URL.revokeObjectURL(preview);
    preview = URL.createObjectURL(upload);
    image.src = preview;
    image.hidden = remove.hidden = false;
    shop.elements.RemoveLogo.value = 'no';
};
remove.onclick = () => {
    file.value = '';
    if (preview) URL.revokeObjectURL(preview);
    image.removeAttribute('src');
    image.hidden = remove.hidden = result.hidden = true;
    shop.elements.RemoveLogo.value = 'yes';
};
shop.onsubmit = async event => {
    event.preventDefault();
    if (submit.disabled) return;
    submit.disabled = true;
    const next = shop.dataset.next;
    delete shop.dataset.next;
    shop.inert = true;
    submit.textContent = 'Saving…';
    try {
        const response = await fetch(shop.action, {method:'POST', body:new FormData(shop)});
        if (!response.ok) throw new Error();
        const check = await response.json();
        if (check.ready && next) location.assign(next);
        if (check.ready) {
            file.value = '';
            shop.elements.RemoveLogo.value = 'no';
        }
        message(check.value, check.ready);
    } catch {
        message('Unable to save. Check your setup session and try again.');
    } finally {
        shop.inert = false;
        submit.disabled = false;
        submit.textContent = 'Save configuration';
    }
};
submit.disabled = false;

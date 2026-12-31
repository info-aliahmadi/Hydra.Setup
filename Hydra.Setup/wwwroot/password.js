for (const toggle of document.querySelectorAll('.password .toggle')) {
    const input = document.getElementById(toggle.getAttribute('aria-controls'));
    toggle.onclick = () => {
        const show = input.type === 'password';
        input.type = show ? 'text' : 'password';
        toggle.title = show ? 'Hide password' : 'Show password';
        toggle.setAttribute('aria-label', toggle.title);
        toggle.classList.toggle('revealed', show);
    };
}

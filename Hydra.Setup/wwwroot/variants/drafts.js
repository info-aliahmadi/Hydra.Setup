export async function requestDraft(form, draft) {
    const body = new FormData();
    body.set('__RequestVerificationToken', form.elements.__RequestVerificationToken.value);
    if (draft) body.set('draft', JSON.stringify(draft));
    const action = draft ? 'save' : 'read';
    const response = await fetch('/install/draft/variants/' + action, {method: 'POST', body});
    if (!response.ok) throw new Error('Variant draft unavailable');
    return response.status === 204 ? null : response.json();
}

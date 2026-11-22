// Progressive enhancements for the todos pages. Forms post and navigate normally; this script only adds keyboard
// shortcuts, light dismiss for delete confirmations, and focus management.
(() => {
    const createForm = document.querySelector('form[data-todo-create]');
    const cancelLink = document.querySelector('[data-todo-cancel]');

    // After a failed submission the page is the POST response, so cancel navigates to the list to discard the errors.
    // Otherwise there's nothing to discard on the server, so just clear the fields.
    function cancelCreate(event) {
        if (createForm.classList.contains('has-errors')) {
            if (!event) cancelLink.click();
            return;
        }
        event?.preventDefault();
        createForm.reset();
        document.activeElement?.blur();
    }

    if (createForm && cancelLink) {
        cancelLink.addEventListener('click', cancelCreate);
    }

    const openDeleteConfirmations = () => document.querySelectorAll('details.todo-delete[open]');

    function closeDeleteConfirmations(except) {
        for (const details of openDeleteConfirmations()) {
            if (!details.contains(except)) details.open = false;
        }
    }

    // toggle doesn't bubble, so listen during capture.
    document.addEventListener('toggle', event => {
        if (event.target.matches('details.todo-delete') && event.target.open) {
            event.target.querySelector('form button[type=submit]').focus();
        }
    }, true);

    document.addEventListener('click', event => closeDeleteConfirmations(event.target));
    document.addEventListener('focusin', event => closeDeleteConfirmations(event.target));

    document.addEventListener('keydown', event => {
        if (event.key !== 'Escape' || event.defaultPrevented) return;

        const open = event.target.closest?.('details.todo-delete[open]');
        if (open) {
            event.preventDefault();
            open.open = false;
            open.querySelector('summary').focus();
        } else if (createForm && event.target.form === createForm) {
            event.preventDefault();
            cancelCreate();
        }
    });

    document.querySelector('.todo-flash')?.scrollIntoView({ block: 'nearest' });
})();

(() => {
    const phone = window.matchMedia('(max-width: 720px)');
    const filters = document.querySelector('.report-filter-details');
    if (filters) {
        const hasFilters = [...filters.querySelectorAll('input, select')].some(field => field.value !== '');
        const updateFilters = () => { filters.open = !phone.matches || hasFilters; };
        phone.addEventListener('change', updateFilters);
        updateFilters();
    }
    const sidebar = document.querySelector('.sidebar');
    const toggle = document.getElementById('navigation-toggle');
    if (sidebar && toggle) {
        const shell = document.querySelector('.shell');
        const tabs = document.querySelector('.app-tabs');
        const openButtons = [...document.querySelectorAll('[data-navigation-open]')];
        let opener = toggle;
        const toggleLabel = toggle.querySelector('[data-navigation-label]');
        sidebar.classList.add('navigation-ready');
        const backdrop = document.createElement('button');
        backdrop.type = 'button';
        backdrop.className = 'navigation-backdrop';
        backdrop.setAttribute('aria-label', 'Close navigation');
        backdrop.tabIndex = -1;
        backdrop.hidden = true;
        sidebar.after(backdrop);
        const close = () => {
            sidebar.removeAttribute('data-menu-open');
            document.body.classList.remove('navigation-open');
            toggle.setAttribute('aria-expanded', 'false');
            toggle.setAttribute('aria-label', 'Open navigation');
            backdrop.hidden = true;
            if (shell) shell.inert = false;
            if (tabs) tabs.inert = false;
            openButtons.forEach(button => button.setAttribute('aria-expanded', 'false'));
            if (toggleLabel) toggleLabel.textContent = 'Menu';
        };
        toggle.addEventListener('click', () => {
            const open = !sidebar.hasAttribute('data-menu-open');
            if (!open) { close(); opener.focus(); return; }
            sidebar.toggleAttribute('data-menu-open', open);
            document.body.classList.add('navigation-open');
            toggle.setAttribute('aria-expanded', String(open));
            toggle.setAttribute('aria-label', 'Close navigation');
            backdrop.hidden = false;
            if (shell) shell.inert = true;
            if (tabs) tabs.inert = true;
            openButtons.forEach(button => button.setAttribute('aria-expanded', 'true'));
            if (toggleLabel) toggleLabel.textContent = 'Close';
            toggle.focus({ preventScroll: true });
        });
        openButtons.forEach(button => button.addEventListener('click', () => {
            opener = button;
            toggle.click();
        }));
        toggle.addEventListener('pointerdown', () => { if (!sidebar.hasAttribute('data-menu-open')) opener = toggle; });
        toggle.addEventListener('keydown', event => {
            if (!sidebar.hasAttribute('data-menu-open') && (event.key === 'Enter' || event.key === ' ')) opener = toggle;
        });
        backdrop.addEventListener('click', () => { close(); opener.focus(); });
        sidebar.addEventListener('keydown', event => {
            if (event.key === 'Escape') { close(); opener.focus(); }
            if (event.key === 'Tab' && sidebar.hasAttribute('data-menu-open')) {
                const controls = [...sidebar.querySelectorAll('a, button, summary')]
                    .filter(element => element.getClientRects().length && !element.disabled);
                const first = controls[0];
                const last = controls.at(-1);
                if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus(); }
                else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
            }
        });
        sidebar.querySelectorAll('nav a').forEach(link => link.addEventListener('click', close));
        window.matchMedia('(min-width: 721px)').addEventListener('change', close);
    }
    document.querySelectorAll('.table-scroll, .report-table-wrap, .cu-scroll, .cu-reset-scroll, .ad-scroll').forEach(region => {
        const table = region.querySelector('table');
        if (!table) return;
        region.tabIndex = 0;
        region.setAttribute('role', 'region');
        if (!region.hasAttribute('aria-label')) region.setAttribute('aria-label', 'Data table');
        if (region.matches('.table-scroll')) region.classList.add('cards-ready');
        const headings = Array.from(table.querySelectorAll('thead th')).map(th => th.textContent.trim());
        table.querySelectorAll('tbody tr').forEach(row => {
            Array.from(row.children).forEach((cell, index) => {
                if (cell.tagName === 'TD' && !cell.hasAttribute('data-label')) cell.dataset.label = headings[index] || 'Actions';
            });
        });
    });
})();

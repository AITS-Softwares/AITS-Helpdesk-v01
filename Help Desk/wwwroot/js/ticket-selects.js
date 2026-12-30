// Keep the original form fields and change handlers, with a compact mobile picker.
(() => {
    if (!document.body.dataset.controller || !HTMLElement.prototype.showPopover) return;
    const mobile = window.matchMedia('(max-width: 720px)');
    const pickers = [];

    document.querySelectorAll('main select:not([multiple])').forEach((select, index) => {
        const wrapper = document.createElement('div');
        wrapper.className = 'ticket-select';
        const trigger = document.createElement('button');
        trigger.type = 'button';
        trigger.className = 'ticket-select-trigger';
        trigger.setAttribute('role', 'combobox');
        trigger.setAttribute('aria-haspopup', 'listbox');
        trigger.setAttribute('aria-expanded', 'false');
        const text = document.createElement('span');
        trigger.append(text);
        const menu = document.createElement('div');
        const error = document.createElement('span');
        error.className = 'ticket-select-error';
        error.setAttribute('role', 'alert');
        error.hidden = true;
        menu.className = 'ticket-select-menu';
        menu.id = `ticket-options-${index}`;
        menu.setAttribute('popover', 'auto');
        menu.setAttribute('role', 'listbox');
        trigger.setAttribute('popovertarget', menu.id);
        trigger.setAttribute('aria-controls', menu.id);
        const label = select.getAttribute('aria-label') || [...select.labels].map(item => {
            const copy = item.cloneNode(true);
            copy.querySelectorAll('input, select, textarea, button').forEach(field => field.remove());
            return copy.textContent.trim();
        }).join(' ') || select.name || 'Choose an option';
        menu.setAttribute('aria-label', label);
        const originalTabIndex = select.getAttribute('tabindex');
        select.before(wrapper);
        wrapper.append(select, trigger, menu, error);
        select.classList.add('ticket-select-native');

        const isOpen = () => menu.matches(':popover-open');
        const position = () => {
            if (!isOpen()) return;
            const rect = trigger.getBoundingClientRect();
            const edge = 12;
            const gap = 6;
            menu.style.width = `${Math.min(Math.max(rect.width, 220), window.innerWidth - edge * 2)}px`;
            const tabs = document.querySelector('.app-tabs');
            const bottom = tabs?.getClientRects().length ? tabs.getBoundingClientRect().top : window.innerHeight;
            const below = bottom - rect.bottom - gap - edge;
            const above = rect.top - gap - edge;
            const openBelow = below >= Math.min(menu.scrollHeight, 320) || below >= above;
            menu.style.maxHeight = `${Math.max(44, Math.min(320, openBelow ? below : above))}px`;
            menu.style.left = `${Math.max(edge, Math.min(rect.left, window.innerWidth - menu.offsetWidth - edge))}px`;
            menu.style.top = `${Math.max(edge, openBelow ? rect.bottom + gap : rect.top - gap - menu.offsetHeight)}px`;
        };
        const sync = () => {
            text.textContent = select.selectedOptions[0]?.textContent || 'Select an option';
            trigger.disabled = select.disabled;
            trigger.setAttribute('aria-label', `${label}: ${text.textContent}`);
            trigger.setAttribute('aria-required', String(select.required));
            if (select.validity.valid) {
                trigger.removeAttribute('aria-invalid');
                error.hidden = true;
                error.textContent = '';
            }
            const style = getComputedStyle(select);
            trigger.style.setProperty('--select-background', style.backgroundColor);
            trigger.style.setProperty('--select-color', style.color);
        };
        const close = () => {
            if (isOpen()) menu.hidePopover();
        };
        const renderOptions = () => {
            menu.replaceChildren();
            [...select.options].filter(option => !option.hidden).forEach(option => {
                const item = document.createElement('button');
                item.type = 'button';
                item.className = 'ticket-select-option';
                item.setAttribute('role', 'option');
                item.setAttribute('aria-selected', String(option.selected));
                item.tabIndex = -1;
                item.disabled = option.disabled || option.parentElement.disabled === true;
                item.textContent = option.textContent;
                item.addEventListener('click', () => {
                    const changed = select.selectedIndex !== option.index;
                    select.selectedIndex = option.index;
                    sync();
                    close();
                    trigger.focus({ preventScroll: true });
                    if (changed) {
                        select.dispatchEvent(new Event('input', { bubbles: true }));
                        select.dispatchEvent(new Event('change', { bubbles: true }));
                    }
                });
                menu.append(item);
            });
        };
        let preferLast = false;
        const focusOptions = () => {
            const options = [...menu.querySelectorAll('button:not(:disabled)')];
            const selected = options.find(item => item.getAttribute('aria-selected') === 'true');
            const target = selected || (preferLast ? options.at(-1) : options[0]);
            target?.focus({ preventScroll: true });
            target?.scrollIntoView({ block: 'nearest' });
            preferLast = false;
        };
        trigger.addEventListener('click', event => {
            if (!mobile.matches || select.disabled) { event.preventDefault(); return; }
            if (!isOpen()) renderOptions();
        });
        trigger.addEventListener('keydown', event => {
            if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
                event.preventDefault();
                preferLast = event.key === 'ArrowUp';
                if (!isOpen()) trigger.click();
            }
        });
        let search = '';
        let lastKeyTime = 0;
        menu.addEventListener('keydown', event => {
            if (event.key === 'Tab') { close(); trigger.focus({ preventScroll: true }); return; }
            if (event.key === 'Escape') {
                event.preventDefault();
                close();
                trigger.focus({ preventScroll: true });
                return;
            }
            const options = [...menu.querySelectorAll('button:not(:disabled)')];
            const current = options.indexOf(document.activeElement);
            let target;
            switch (event.key) {
                case 'ArrowDown': target = options[Math.min(current + 1, options.length - 1)]; break;
                case 'ArrowUp': target = options[Math.max(current - 1, 0)]; break;
                case 'Home': target = options[0]; break;
                case 'End': target = options.at(-1); break;
                default:
                    if (event.key.length !== 1 || event.ctrlKey || event.metaKey || event.altKey) return;
                    search = Date.now() - lastKeyTime > 700 ? event.key : search + event.key;
                    lastKeyTime = Date.now();
                    target = options.find(item => item.textContent.trim().toLowerCase().startsWith(search.toLowerCase()));
            }
            if (target) { event.preventDefault(); target.focus(); }
        });
        menu.addEventListener('toggle', () => {
            trigger.setAttribute('aria-expanded', String(isOpen()));
            if (isOpen()) { position(); focusOptions(); }
        });
        select.addEventListener('change', sync);
        select.addEventListener('focus', () => { if (mobile.matches) trigger.focus(); });
        select.addEventListener('invalid', event => {
            if (!mobile.matches) return;
            event.preventDefault();
            trigger.setAttribute('aria-invalid', 'true');
            error.textContent = select.validationMessage;
            error.hidden = false;
            trigger.focus();
        });
        select.form?.addEventListener('reset', () => setTimeout(sync, 0));
        new MutationObserver(() => { sync(); if (isOpen()) close(); })
            .observe(select, { subtree: true, childList: true, attributes: true, attributeFilter: ['disabled', 'hidden', 'selected', 'data-priority'] });
        const updateViewport = () => {
            close();
            if (mobile.matches) {
                select.tabIndex = -1;
                select.setAttribute('aria-hidden', 'true');
            } else {
                select.removeAttribute('aria-hidden');
                if (originalTabIndex === null) select.removeAttribute('tabindex');
                else select.setAttribute('tabindex', originalTabIndex);
            }
            sync();
        };
        mobile.addEventListener('change', updateViewport);
        updateViewport();
        pickers.push({ position });
    });
    const reposition = () => pickers.forEach(picker => picker.position());
    window.addEventListener('resize', reposition);
    window.addEventListener('scroll', reposition, true);
})();

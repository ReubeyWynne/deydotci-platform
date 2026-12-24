(() => {
  document.addEventListener('click', async (event) => {
    const copyBtn = event.target.closest('[data-copy],[data-copy-target]');
    if (copyBtn) {
      const target = copyBtn.dataset.copyTarget ? document.querySelector(copyBtn.dataset.copyTarget) : null;
      const value = copyBtn.dataset.copy || (target ? target.textContent.trim() : '');
      if (!value || !navigator.clipboard) return;
      try {
        await navigator.clipboard.writeText(value);
        const orig = copyBtn.textContent;
        copyBtn.textContent = 'Copied';
        setTimeout(() => { if (copyBtn.textContent === 'Copied') copyBtn.textContent = orig; }, 1600);
      } catch {}
      return;
    }

    const preselect = event.target.closest('[data-preselect-field]');
    if (preselect) {
      const dialogId = preselect.getAttribute('commandfor') || preselect.dataset.preselectTarget;
      const dialog = dialogId ? document.getElementById(dialogId) : null;
      const field = dialog && dialog.querySelector(`[name="${CSS.escape(preselect.dataset.preselectField)}"]`);
      if (field) {
        field.value = preselect.dataset.preselectValue || '';
        field.dispatchEvent(new Event('input', { bubbles: true }));
        field.dispatchEvent(new Event('change', { bubbles: true }));
      }
      return;
    }

    const toggle = event.target.closest('[data-inline-toggle]');
    if (toggle) {
      const wrap = toggle.closest('[data-inline-editor]');
      if (!wrap) return;
      const open = toggle.dataset.inlineToggle === 'open';
      const view = wrap.querySelector('[data-inline-view]');
      const edit = wrap.querySelector('[data-inline-form]');
      if (view) view.hidden = open;
      if (edit) edit.hidden = !open;
      if (open && edit) {
        const input = edit.querySelector('input:not([type="hidden"])');
        if (input) { input.focus(); input.select(); }
      }
    }
  });

  document.addEventListener('keydown', (event) => {
    if (event.key !== 'Escape') return;
    const form = event.target.closest('[data-inline-form]');
    if (!form) return;
    const wrap = form.closest('[data-inline-editor]');
    const view = wrap && wrap.querySelector('[data-inline-view]');
    if (view) { form.hidden = true; view.hidden = false; }
  });

  document.addEventListener('input', (event) => {
    const input = event.target.closest('[data-filter-list]');
    if (!input) return;
    const list = document.getElementById(input.dataset.filterList);
    if (!list) return;
    const query = input.value.trim().toLowerCase();
    let shown = 0, total = 0;
    for (const item of list.querySelectorAll('[data-filter-item], tbody tr')) {
      total++;
      const text = (item.dataset.filterText || item.textContent || '').toLowerCase();
      const match = !query || text.includes(query);
      item.hidden = !match;
      if (match) shown++;
    }
    const count = input.dataset.filterCount ? document.getElementById(input.dataset.filterCount) : null;
    if (count) count.textContent = query ? `${shown} of ${total}` : `${total}`;
  });

  // A mouse opens a [data-hover-menu] by pointing at it. The first click then keeps it open, instead of closing it again.
  const hoverMenu = (node) => (node instanceof Element ? node.closest('[data-hover-menu]') : null);
  const closing = new WeakMap();
  document.addEventListener('pointerover', (event) => {
    const menu = hoverMenu(event.target);
    if (!menu || event.pointerType !== 'mouse') return;
    clearTimeout(closing.get(menu));
    const popover = menu.querySelector('[popover]');
    if (menu.contains(event.relatedTarget) || popover.matches(':popover-open')) return;
    popover.showPopover();
    menu.dataset.hoverMenu = 'open';
  });
  document.addEventListener('pointerout', (event) => {
    const menu = hoverMenu(event.target);
    if (!menu || menu.contains(event.relatedTarget) || menu.dataset.hoverMenu !== 'open') return;
    closing.set(
      menu,
      setTimeout(() => {
        // A click may have pinned the menu since then.
        if (menu.dataset.hoverMenu === 'open') menu.querySelector('[popover]').hidePopover();
      }, 250),
    );
  });
  document.addEventListener(
    'toggle',
    (event) => {
      const menu = event.newState === 'closed' && hoverMenu(event.target);
      if (menu) menu.dataset.hoverMenu = '';
    },
    true,
  );
  document.addEventListener('click', (event) => {
    const menu = hoverMenu(event.target);
    if (menu?.dataset.hoverMenu !== 'open' || !event.target.closest('[commandfor]')) return;
    event.preventDefault();
    menu.dataset.hoverMenu = '';
  });
})();

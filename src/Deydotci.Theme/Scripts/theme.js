// Filters the rows that a page already shows.
(() => {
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
})();

// AeroFlow - generic client-side pagination so dashboards and lists never need long scrolling.
// Usage: add data-page-size="10" to a <table> (rows of tbody are paged) or to any container (its direct children are paged).
(function () {
    function itemsOf(el) {
        if (el.tagName === 'TABLE') return [].slice.call((el.tBodies[0] || { rows: [] }).rows);
        return [].slice.call(el.children).filter(function (c) { return !c.classList.contains('af-pager'); });
    }
    function init(el) {
        var per = parseInt(el.getAttribute('data-page-size'), 10) || 10;
        var items = itemsOf(el);
        if (items.length <= per) return;
        var pages = Math.ceil(items.length / per), cur = 1;

        var nav = document.createElement('nav');
        nav.className = 'af-pager mt-3';
        nav.setAttribute('aria-label', 'Pages');
        el.parentNode.insertBefore(nav, el.nextSibling);

        function windowOf() {                                   // 1 … 4 5 6 … 20
            var out = [], from = Math.max(1, cur - 1), to = Math.min(pages, cur + 1);
            if (from > 1) { out.push(1); if (from > 2) out.push('…'); }
            for (var p = from; p <= to; p++) out.push(p);
            if (to < pages) { if (to < pages - 1) out.push('…'); out.push(pages); }
            return out;
        }
        function render() {
            var a = (cur - 1) * per + 1, b = Math.min(cur * per, items.length);
            var h = '<div class="d-flex flex-wrap justify-content-between align-items-center gap-2">' +
                '<small class="text-muted">Showing ' + a + '–' + b + ' of ' + items.length + '</small>' +
                '<ul class="pagination pagination-sm mb-0">' +
                '<li class="page-item' + (cur === 1 ? ' disabled' : '') + '"><a class="page-link" href="#" data-p="' + (cur - 1) + '">‹ Prev</a></li>';
            windowOf().forEach(function (p) {
                h += p === '…' ? '<li class="page-item disabled"><span class="page-link">…</span></li>'
                    : '<li class="page-item' + (p === cur ? ' active' : '') + '"><a class="page-link" href="#" data-p="' + p + '">' + p + '</a></li>';
            });
            h += '<li class="page-item' + (cur === pages ? ' disabled' : '') + '"><a class="page-link" href="#" data-p="' + (cur + 1) + '">Next ›</a></li></ul></div>';
            nav.innerHTML = h;
        }
        function show(p) {
            cur = p;
            items.forEach(function (it, i) { it.style.display = (i >= (cur - 1) * per && i < cur * per) ? '' : 'none'; });
            render();
        }
        nav.addEventListener('click', function (e) {
            var a = e.target.closest('[data-p]'); if (!a) return;
            e.preventDefault();
            var p = parseInt(a.getAttribute('data-p'), 10);
            if (p >= 1 && p <= pages) show(p);
        });
        show(1);
    }
    document.addEventListener('DOMContentLoaded', function () { document.querySelectorAll('[data-page-size]').forEach(init); });
})();

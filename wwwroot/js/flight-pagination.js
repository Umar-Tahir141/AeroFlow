// AeroFlow - client-side pagination for flight lists (5 per page).
// All flights stay inside the one form, so a selection made on page 1 is kept while browsing other pages.
(function () {
    function init(list) {
        var per = parseInt(list.getAttribute('data-paginate') || '5', 10);
        var items = Array.prototype.slice.call(list.children).filter(function (c) { return c.classList.contains('flight-item'); });
        if (items.length <= per) return;

        var pages = Math.ceil(items.length / per);
        var nav = document.createElement('nav');
        nav.className = 'mb-4';
        nav.setAttribute('aria-label', 'Flight results pages');
        list.parentNode.insertBefore(nav, list.nextSibling);

        function render(cur) {
            var from = (cur - 1) * per + 1, to = Math.min(cur * per, items.length);
            var html = '<div class="text-center text-muted small mb-2">Showing ' + from + '–' + to + ' of ' + items.length + ' flights</div>' +
                '<ul class="pagination justify-content-center mb-0">' +
                '<li class="page-item' + (cur === 1 ? ' disabled' : '') + '"><a class="page-link" href="#" data-page="' + (cur - 1) + '">Previous</a></li>';
            for (var p = 1; p <= pages; p++)
                html += '<li class="page-item' + (p === cur ? ' active' : '') + '"><a class="page-link" href="#" data-page="' + p + '">' + p + '</a></li>';
            html += '<li class="page-item' + (cur === pages ? ' disabled' : '') + '"><a class="page-link" href="#" data-page="' + (cur + 1) + '">Next</a></li></ul>';
            nav.innerHTML = html;
        }

        function show(cur, scroll) {
            items.forEach(function (it, i) { it.style.display = (i >= (cur - 1) * per && i < cur * per) ? '' : 'none'; });
            render(cur);
            if (scroll) list.scrollIntoView({ behavior: 'smooth', block: 'start' });
        }

        nav.addEventListener('click', function (e) {
            var a = e.target.closest('[data-page]');
            if (!a) return;
            e.preventDefault();
            var p = parseInt(a.getAttribute('data-page'), 10);
            if (p >= 1 && p <= pages) show(p, true);
        });
        show(1, false);
    }
    document.addEventListener('DOMContentLoaded', function () {
        document.querySelectorAll('[data-paginate]').forEach(init);
    });
})();

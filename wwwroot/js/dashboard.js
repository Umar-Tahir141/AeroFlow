// AeroFlow — Customer Dashboard interactions

document.addEventListener('DOMContentLoaded', function () {
    var menuBtn = document.getElementById('dashboardMenuBtn');
    var sidebar = document.getElementById('dashboardSidebar');

    if (menuBtn && sidebar) {
        menuBtn.addEventListener('click', function () {
            sidebar.classList.toggle('open');
        });

        // Close the sidebar when a nav link is tapped on mobile.
        sidebar.querySelectorAll('a').forEach(function (link) {
            link.addEventListener('click', function () {
                sidebar.classList.remove('open');
            });
        });
    }
});

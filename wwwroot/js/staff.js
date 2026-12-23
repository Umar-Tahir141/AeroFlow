// AeroFlow - staff interface interactions
document.addEventListener('DOMContentLoaded', function () {
    // Fill the shared "Edit flight" modal from the clicked row's data-* attributes.
    // The form posts to Staff/ChangeSchedule, which saves to the database.
    document.querySelectorAll('.edit-flight-btn').forEach(function (btn) {
        btn.addEventListener('click', function () {
            document.getElementById('editId').value = btn.getAttribute('data-id');
            document.getElementById('editFlightNumber').textContent = btn.getAttribute('data-flight');
            document.getElementById('editFlightRoute').textContent = btn.getAttribute('data-route');
            document.getElementById('editDep').value = btn.getAttribute('data-dep');
            document.getElementById('editArr').value = btn.getAttribute('data-arr');
            document.getElementById('editStatus').value = btn.getAttribute('data-status');
        });
    });
});

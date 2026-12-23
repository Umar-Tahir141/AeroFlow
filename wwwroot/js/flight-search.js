// AeroFlow — flight search form helper behaviour

document.addEventListener('DOMContentLoaded', function () {
    var departureInput = document.querySelector('input[name="DepartureDate"]');
    var returnInput = document.querySelector('input[name="ReturnDate"]');

    // Keep the return date from being set earlier than the departure date.
    if (departureInput && returnInput) {
        function syncMinReturn() {
            if (departureInput.value) {
                returnInput.min = departureInput.value;
                if (returnInput.value && returnInput.value < departureInput.value) {
                    returnInput.value = departureInput.value;
                }
            }
        }
        departureInput.addEventListener('change', syncMinReturn);
        syncMinReturn();
    }

    // Prevent picking a departure date in the past.
    if (departureInput) {
        var today = new Date().toISOString().split('T')[0];
        departureInput.min = today;
    }
});

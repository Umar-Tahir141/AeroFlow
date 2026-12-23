// AeroFlow — shared site interactions (customer-facing pages)

document.addEventListener('DOMContentLoaded', function () {

    // ----- Trip type toggle: show/hide return date field -----
    var oneway = document.getElementById('tripOneway');
    var roundtrip = document.getElementById('tripRoundtrip');
    var returnGroup = document.getElementById('returnDateGroup');

    function syncTripType() {
        if (!returnGroup) return;
        if (roundtrip && roundtrip.checked) {
            returnGroup.style.display = 'block';
        } else {
            returnGroup.style.display = 'none';
        }
    }
    if (oneway) oneway.addEventListener('change', syncTripType);
    if (roundtrip) roundtrip.addEventListener('change', syncTripType);
    syncTripType();

    // ----- Swap origin / destination -----
    var swapBtn = document.getElementById('swapAirports');
    var originSelect = document.getElementById('originSelect');
    var destinationSelect = document.getElementById('destinationSelect');
    if (swapBtn && originSelect && destinationSelect) {
        swapBtn.addEventListener('click', function () {
            var temp = originSelect.value;
            originSelect.value = destinationSelect.value;
            destinationSelect.value = temp;
        });
    }

    // ----- Passenger stepper (adults / children / seniors) -----
    document.querySelectorAll('.stepper-btn').forEach(function (btn) {
        btn.addEventListener('click', function () {
            var targetName = btn.getAttribute('data-target');
            var step = parseInt(btn.getAttribute('data-step'), 10);
            var input = document.querySelector('input[name="' + targetName + '"]');
            if (!input) return;

            var min = parseInt(input.getAttribute('min') || '0', 10);
            var max = parseInt(input.getAttribute('max') || '9', 10);
            var value = parseInt(input.value || '0', 10) + step;
            value = Math.max(min, Math.min(max, value));
            input.value = value;
            updatePassengerSummary();
        });
    });

    function updatePassengerSummary() {
        var summary = document.getElementById('passengerSummaryText');
        if (!summary) return;
        var adults = parseInt(document.querySelector('input[name="Adults"]')?.value || '1', 10);
        var children = parseInt(document.querySelector('input[name="Children"]')?.value || '0', 10);
        var seniors = parseInt(document.querySelector('input[name="Seniors"]')?.value || '0', 10);

        var parts = [adults + ' Adult' + (adults !== 1 ? 's' : '')];
        if (children > 0) parts.push(children + ' Child' + (children !== 1 ? 'ren' : ''));
        if (seniors > 0) parts.push(seniors + ' Senior' + (seniors !== 1 ? 's' : ''));
        summary.textContent = parts.join(', ');
    }
    updatePassengerSummary();

    // ----- Simple client-side "required field" visual feedback (demo only) -----
    document.querySelectorAll('form[novalidate]').forEach(function (form) {
        form.addEventListener('submit', function (e) {
            var invalid = form.querySelectorAll(':invalid');
            invalid.forEach(function (el) { el.classList.add('is-invalid'); });
        });
    });
});

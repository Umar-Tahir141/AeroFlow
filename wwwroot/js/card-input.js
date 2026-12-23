// AeroFlow - credit card input: digits only, maximum 16, a space after every 4 digits, red hint until exactly 16 digits.
(function () {
    function format(digits) { return digits.replace(/(\d{4})(?=\d)/g, '$1 '); }

    function init(input) {
        input.setAttribute('maxlength', '19');            // 16 digits + 3 spaces
        input.setAttribute('inputmode', 'numeric');
        input.setAttribute('autocomplete', 'off');
        input.setAttribute('pattern', '[0-9 ]*');
        if (!input.placeholder || input.placeholder.indexOf('card number') > -1) input.placeholder = '0000 0000 0000 0000';

        var hint = document.createElement('div');
        hint.className = 'card-hint text-danger small mt-1';
        hint.style.display = 'none';
        input.parentNode.insertBefore(hint, input.nextSibling);

        function update() {
            var n = input.value.replace(/\D/g, '').length;
            if (n === 0) { hint.style.display = 'none'; input.setCustomValidity(input.required ? 'Enter your 16-digit card number.' : ''); return; }
            if (n < 16) { hint.textContent = 'Card number must be exactly 16 digits (' + n + '/16 entered).'; hint.style.display = ''; input.setCustomValidity('Card number must be exactly 16 digits.'); }
            else { hint.style.display = 'none'; input.setCustomValidity(''); }
        }

        input.addEventListener('input', function () {
            // keep the caret next to the same digit after re-formatting
            var pos = input.selectionStart || 0;
            var digitsBefore = input.value.slice(0, pos).replace(/\D/g, '').length;
            var digits = input.value.replace(/\D/g, '').slice(0, 16);   // letters and symbols are dropped, never more than 16 digits
            var formatted = format(digits);
            input.value = formatted;
            var np = 0, seen = 0;
            while (np < formatted.length && seen < digitsBefore) { if (/\d/.test(formatted[np])) seen++; np++; }
            if (formatted[np] === ' ' && np === formatted.length - 0) np++;
            try { input.setSelectionRange(np, np); } catch (e) { }
            update();
        });
        input.addEventListener('blur', update);

        // stop non-digit keys before they appear (editing keys and shortcuts still work)
        input.addEventListener('keydown', function (e) {
            if (e.ctrlKey || e.metaKey || e.altKey || e.key.length > 1) return;
            if (!/\d/.test(e.key)) e.preventDefault();
        });

        if (input.form) input.form.addEventListener('submit', function (e) {
            var n = input.value.replace(/\D/g, '').length;
            if ((n > 0 || input.required) && n !== 16) { e.preventDefault(); update(); hint.textContent = 'Card number must be exactly 16 digits (' + n + '/16 entered).'; hint.style.display = ''; input.focus(); }
        });
        input.value = format(input.value.replace(/\D/g, '').slice(0, 16));
    }
    document.addEventListener('DOMContentLoaded', function () { document.querySelectorAll('.js-card').forEach(init); });
})();

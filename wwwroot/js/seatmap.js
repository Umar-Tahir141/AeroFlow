// AeroFlow seat maps: (1) pick seats while booking, (2) change seats on an existing booking, (3) admin seat-map editor.
(function () {
    function lbl(el) { return el.querySelector('.sm-lbl'); }

    // ===================== 1. pick while booking =====================
    function initPicker(root) {
        var picks = {};                       // picks[scheduleId][paxIndex] = {id,label}
        var active = 0;
        var chips = [].slice.call(root.querySelectorAll('.sp-chip'));
        var holder = document.getElementById('seatPickInputs');
        var summary = root.querySelector('.sp-summary');

        function paxName(i) {
            var f = document.querySelector('[name="Passengers[' + i + '].FirstName"]'), l = document.querySelector('[name="Passengers[' + i + '].LastName"]');
            var n = (((f && f.value) || '') + ' ' + ((l && l.value) || '')).trim();
            return n || ('Passenger ' + (i + 1));
        }
        function curSchedule() { var m = root.querySelector('.sp-panel.active .seatmap'); return m ? m.dataset.schedule : null; }

        // Re-draw the yellow "selected" seats of one map from the picks (seat shows the passenger number).
        function paint(map) {
            var s = map.dataset.schedule;
            map.querySelectorAll('button.sm-seat.st-selected').forEach(function (el) { el.classList.remove('st-selected'); lbl(el).textContent = el.dataset.letter; });
            var m = picks[s] || {};
            Object.keys(m).forEach(function (i) {
                var el = map.querySelector('button.sm-seat[data-seat="' + m[i].id + '"]');
                if (el) { el.classList.add('st-selected'); lbl(el).textContent = (+i + 1); }
            });
        }

        function refresh() {
            var s = curSchedule();
            chips.forEach(function (c, i) {
                var p = s && picks[s] && picks[s][i];
                c.classList.toggle('active', i === active);
                c.innerHTML = '<span class="sp-n">' + (i + 1) + '</span>' + paxName(i) + (p ? ' <span class="sp-seat">' + p.label + '</span>' : '');
            });
            holder.innerHTML = ''; summary.innerHTML = '';
            var any = false;
            Object.keys(picks).forEach(function (sid) {
                var map = root.querySelector('.seatmap[data-schedule="' + sid + '"]');
                Object.keys(picks[sid]).forEach(function (i) {
                    any = true;
                    var inp = document.createElement('input');
                    inp.type = 'hidden'; inp.name = 'SeatPicks'; inp.value = sid + ':' + i + ':' + picks[sid][i].id;
                    holder.appendChild(inp);
                    var b = document.createElement('span'); b.className = 'sp-badge';
                    b.innerHTML = '<b>' + (+i + 1) + '</b> ' + paxName(+i) + ' · ' + (map ? map.dataset.flight : '') + ' · seat <b>' + picks[sid][i].label + '</b>';
                    summary.appendChild(b);
                });
            });
            if (!any) summary.textContent = 'No seats selected yet. Skip this and we will seat your party together automatically.';
            root.querySelectorAll('.seatmap').forEach(paint);
        }

        chips.forEach(function (c, i) { c.addEventListener('click', function () { active = i; refresh(); }); });
        document.querySelectorAll('[name^="Passengers["]').forEach(function (inp) { inp.addEventListener('input', refresh); });

        root.querySelectorAll('.sp-tab').forEach(function (t) {
            t.addEventListener('click', function () {
                root.querySelectorAll('.sp-tab').forEach(function (x) { x.classList.toggle('active', x === t); });
                root.querySelectorAll('.sp-panel').forEach(function (p) {
                    var on = p.dataset.schedule === t.dataset.schedule;
                    p.classList.toggle('active', on); p.style.display = on ? '' : 'none';
                });
                refresh();
            });
        });

        root.addEventListener('click', function (e) {
            var btn = e.target.closest('button.sm-seat'); if (!btn || btn.dataset.state !== 'free') return;
            var map = btn.closest('.seatmap'), s = map.dataset.schedule, id = btn.dataset.seat;
            picks[s] = picks[s] || {};
            if (picks[s][active] && picks[s][active].id === id) { delete picks[s][active]; refresh(); return; }   // click again = deselect
            Object.keys(picks[s]).forEach(function (i) { if (picks[s][i].id === id) delete picks[s][i]; });         // take over from another passenger
            picks[s][active] = { id: id, label: btn.dataset.label };
            for (var k = 1; k <= chips.length; k++) { var n = (active + k) % chips.length; if (!picks[s][n]) { active = n; break; } }   // next passenger
            refresh();
        });
        refresh();
    }

    // ===================== 2. change seats on an existing booking =====================
    function initChange(form) {
        var chips = [].slice.call(form.querySelectorAll('.sp-chip'));
        var active = chips.length ? chips[0] : null;

        // label each passenger's current seat with the passenger number
        chips.forEach(function (c, i) {
            var el = c.dataset.seat ? form.querySelector('.sm-seat[data-seat-id="' + c.dataset.seat + '"]') : null;
            if (el) { lbl(el).textContent = i + 1; }
        });
        function mark() {
            chips.forEach(function (c) { c.classList.toggle('active', c === active); });
            form.querySelectorAll('.sm-active').forEach(function (e) { e.classList.remove('sm-active'); });
            if (active && active.dataset.seat) { var el = form.querySelector('.sm-seat[data-seat-id="' + active.dataset.seat + '"]'); if (el) el.classList.add('sm-active'); }
        }
        chips.forEach(function (c) { c.addEventListener('click', function () { active = c; mark(); }); });
        mark();

        form.addEventListener('click', function (e) {
            var btn = e.target.closest('button.sm-seat'); if (!btn || btn.dataset.state !== 'free' || !active) return;
            if (!confirm('Move ' + active.dataset.name + ' to seat ' + btn.dataset.label + '?')) return;
            form.querySelector('[name="passengerId"]').value = active.dataset.pax;
            form.querySelector('[name="seatId"]').value = btn.dataset.seat;
            form.submit();
        });
    }

    document.addEventListener('DOMContentLoaded', function () {
        var p = document.getElementById('seatPicker'); if (p) initPicker(p);
        document.querySelectorAll('.seat-change-form').forEach(initChange);
    });

    // ===================== 3. admin seat-map editor =====================
    window.AFSeatEditor = function (cfg) {
        var seats = {};                                   // "12F" -> {row,letter,class,smoking}
        cfg.seats.forEach(function (s) { seats[s.row + s.letter] = { row: s.row, letter: s.letter, class: s.class, smoking: s.smoking }; });
        var letters = ['A', 'B', 'C', 'D', 'E', 'F'];
        Object.keys(seats).forEach(function (k) { if (letters.indexOf(seats[k].letter) < 0) letters.push(seats[k].letter); });
        letters.sort();
        var brush = 'Club', grid = document.getElementById('edGrid'), summary = document.getElementById('edSummary'), msg = document.getElementById('edMsg');

        function rows() { var r = {}; Object.keys(seats).forEach(function (k) { r[seats[k].row] = 1; }); return Object.keys(r).map(Number).sort(function (a, b) { return a - b; }); }
        function rowClass(r) { var c = {}, best = 'Club', n = 0; letters.forEach(function (l) { var s = seats[r + l]; if (s) { c[s.class] = (c[s.class] || 0) + 1; if (c[s.class] > n) { n = c[s.class]; best = s.class; } } }); return best; }

        function render() {
            grid.innerHTML = '';
            var prev = 0, prevCabin = '';
            rows().forEach(function (r) {
                var cabin = rowClass(r), col = document.createElement('div');
                col.className = 'sm-col cl-' + cabin + (cabin !== prevCabin ? ' sm-first' : '') + (prev && r > prev + 1 ? ' sm-exit' : '');
                col.setAttribute('data-cabin', cabin);
                if (prev && r > prev + 1) col.insertAdjacentHTML('beforeend', '<i class="sm-ex t"></i><i class="sm-ex b"></i>');
                prev = r; prevCabin = cabin;
                var del = document.createElement('button'); del.type = 'button'; del.className = 'ed-row-del'; del.title = 'Delete row ' + r; del.textContent = '🗑';
                del.addEventListener('click', function () { if (confirm('Delete all seats in row ' + r + '?')) { letters.forEach(function (l) { delete seats[r + l]; }); render(); } });
                col.appendChild(del);
                letters.forEach(function (l) {
                    if (l === 'D') { var n = document.createElement('span'); n.className = 'sm-rn'; n.textContent = r; col.appendChild(n); }
                    var s = seats[r + l], el = document.createElement('span');
                    if (s) { el.className = 'sm-seat st-free cl-' + s.class; el.innerHTML = '<span class="sm-lbl">' + l + '</span>' + (s.smoking ? '<i class="sm-dot"></i>' : ''); el.title = r + l + ' · ' + s.class + (s.smoking ? ' · smoking' : ''); }
                    else { el.className = 'sm-empty'; el.title = 'Add seat ' + r + l; }
                    el.addEventListener('click', function () { apply(r, l); });
                    col.appendChild(el);
                });
                grid.appendChild(col);
            });
            var c = { First: 0, Business: 0, Club: 0 }, t = 0;
            Object.keys(seats).forEach(function (k) { c[seats[k].class]++; t++; });
            summary.textContent = 'Total ' + t + ' seats — First ' + c.First + ' · Business ' + c.Business + ' · Club ' + c.Club;
        }
        function apply(r, l) {
            var k = r + l, s = seats[k];
            if (brush === 'Remove') { delete seats[k]; }
            else if (brush === 'Smoke') { if (s) s.smoking = !s.smoking; }
            else if (s) { s.class = brush; }
            else { seats[k] = { row: r, letter: l, class: brush, smoking: false }; }
            render();
        }
        document.querySelectorAll('.ed-brush').forEach(function (b) {
            b.addEventListener('click', function () { brush = b.dataset.brush; document.querySelectorAll('.ed-brush').forEach(function (x) { x.classList.toggle('active', x === b); }); });
        });
        document.getElementById('edAddRow').addEventListener('click', function () {
            var cls = document.getElementById('edRowClass').value, cnt = Math.max(1, parseInt(document.getElementById('edRowCount').value || '1', 10));
            var cols = (document.getElementById('edRowLetters').value || 'ABCDEF').toUpperCase().replace(/[^A-K]/g, '').split('');
            var next = (rows().pop() || 0) + 1;
            for (var i = 0; i < cnt; i++) cols.forEach(function (l) { seats[(next + i) + l] = { row: next + i, letter: l, class: cls, smoking: false }; if (letters.indexOf(l) < 0) { letters.push(l); letters.sort(); } });
            render();
        });
        document.getElementById('edSave').addEventListener('click', function () {
            var list = Object.keys(seats).map(function (k) { return seats[k]; });
            msg.className = 'alert alert-secondary'; msg.textContent = 'Saving…'; msg.style.display = '';
            fetch(cfg.saveUrl, { method: 'POST', headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': cfg.token }, body: JSON.stringify({ aircraftId: cfg.aircraftId, seats: list }) })
                .then(function (r) { return r.json(); })
                .then(function (d) { msg.className = 'alert ' + (d.ok ? 'alert-success' : 'alert-danger'); msg.textContent = d.message; })
                .catch(function () { msg.className = 'alert alert-danger'; msg.textContent = 'Could not save. Check your connection and try again.'; });
        });
        render();
    };
})();

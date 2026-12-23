// AeroFlow dashboard insights: Chart.js charts, Leaflet map, live weather (Open-Meteo, no API key).
window.AF = window.AF || {};

(function (AF) {
    var PALETTE = ['#0b5fff', '#0b2447', '#f5a524', '#12b76a', '#8b5cf6', '#ef4444', '#06b6d4'];

    // ---- charts -----------------------------------------------------------
    // type: line | bar | doughnut; horizontal=true draws horizontal bars.
    AF.chart = function (canvasId, type, data, opts) {
        var el = document.getElementById(canvasId);
        if (!el || typeof Chart === 'undefined') return;
        opts = opts || {};
        var isRound = type === 'doughnut';
        var ds = {
            label: opts.label || '',
            data: data.values,
            backgroundColor: isRound ? PALETTE : (type === 'line' ? 'rgba(11,95,255,.12)' : '#0b5fff'),
            borderColor: isRound ? '#fff' : '#0b5fff',
            borderWidth: isRound ? 2 : 2,
            borderRadius: type === 'bar' ? 6 : 0,
            fill: type === 'line',
            tension: .35,
            pointRadius: type === 'line' ? 3 : 0
        };
        if (!data.labels.length) { el.parentElement.innerHTML = '<div class="text-muted small text-center pt-5">No data yet</div>'; return; }
        new Chart(el, {
            type: type,
            data: { labels: data.labels, datasets: [ds] },
            options: {
                indexAxis: opts.horizontal ? 'y' : 'x',
                responsive: true, maintainAspectRatio: false,
                plugins: { legend: { display: isRound, position: 'bottom' }, tooltip: { callbacks: opts.prefix || opts.suffix ? { label: function (c) { return (opts.prefix || '') + c.parsed[opts.horizontal ? 'x' : 'y'].toLocaleString() + (opts.suffix || ''); } } : {} } },
                scales: isRound ? {} : {
                    x: { grid: { display: false }, ticks: { font: { size: 10 } } },
                    y: { beginAtZero: true, ticks: { font: { size: 10 } }, grid: { color: '#eef2f8' } }
                }
            }
        });
    };

    // ---- map ----------------------------------------------------------------
    AF.map = function (id, points, lines) {
        var el = document.getElementById(id);
        if (!el || typeof L === 'undefined' || !points.length) return;
        var map = L.map(id, { scrollWheelZoom: false });
        L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 18, attribution: '&copy; OpenStreetMap contributors' }).addTo(map);
        var colors = { origin: '#0b5fff', destination: '#12b76a', hub: '#0b2447' };
        var byIata = {}, bounds = [];
        points.forEach(function (p) {
            byIata[p.iata] = p;
            bounds.push([p.lat, p.lon]);
            L.circleMarker([p.lat, p.lon], { radius: 7, color: '#fff', weight: 2, fillColor: colors[p.kind] || '#0b2447', fillOpacity: 1 })
                .addTo(map).bindPopup('<strong>' + p.city + '</strong> (' + p.iata + ')');
        });
        (lines || []).forEach(function (l) {
            var a = byIata[l.from], b = byIata[l.to];
            if (!a || !b) return;
            // slightly curved line so overlapping routes stay readable
            var midLat = (a.lat + b.lat) / 2 + Math.abs(a.lon - b.lon) * 0.08, midLon = (a.lon + b.lon) / 2;
            var pts = [], steps = 24;
            for (var i = 0; i <= steps; i++) {
                var t = i / steps;
                pts.push([(1 - t) * (1 - t) * a.lat + 2 * (1 - t) * t * midLat + t * t * b.lat,
                          (1 - t) * (1 - t) * a.lon + 2 * (1 - t) * t * midLon + t * t * b.lon]);
            }
            L.polyline(pts, { color: '#0b5fff', weight: 2, opacity: .55, dashArray: '6 6' }).addTo(map);
        });
        map.fitBounds(bounds, { padding: [40, 40], maxZoom: 6 });
        setTimeout(function () { map.invalidateSize(); }, 250);
    };

    // ---- live weather (Open-Meteo) --------------------------------------------
    var WMO = {
        0: ['☀️', 'Clear'], 1: ['🌤️', 'Mostly clear'], 2: ['⛅', 'Partly cloudy'], 3: ['☁️', 'Overcast'],
        45: ['🌫️', 'Fog'], 48: ['🌫️', 'Rime fog'], 51: ['🌦️', 'Light drizzle'], 53: ['🌦️', 'Drizzle'], 55: ['🌧️', 'Heavy drizzle'],
        61: ['🌧️', 'Light rain'], 63: ['🌧️', 'Rain'], 65: ['🌧️', 'Heavy rain'], 71: ['🌨️', 'Light snow'], 73: ['🌨️', 'Snow'], 75: ['❄️', 'Heavy snow'],
        80: ['🌦️', 'Showers'], 81: ['🌧️', 'Heavy showers'], 82: ['⛈️', 'Violent showers'], 95: ['⛈️', 'Thunderstorm'], 96: ['⛈️', 'Thunderstorm + hail'], 99: ['⛈️', 'Severe thunderstorm']
    };
    function wmo(code) { return WMO[code] || WMO[Math.floor(code / 10) * 10] || ['🌡️', 'Weather']; }
    function flight(code, wind) {
        if (code >= 95 || wind >= 60) return ['bad', 'Flight disruption likely'];
        if (code >= 65 || code === 45 || code === 48 || wind >= 40) return ['caution', 'Possible delays'];
        return ['good', 'Good flying weather'];
    }

    AF.weather = function (containerId, spots) {
        var box = document.getElementById(containerId);
        if (!box) return;
        box.innerHTML = '';
        spots.forEach(function (s) {
            var card = document.createElement('div');
            card.className = 'weather-card';
            card.innerHTML = '<div class="wc-city">' + s.name + ' <span class="wc-code">' + s.iata + '</span></div><div class="wc-meta">Loading…</div>';
            box.appendChild(card);
            var url = 'https://api.open-meteo.com/v1/forecast?latitude=' + s.lat + '&longitude=' + s.lon +
                '&current=temperature_2m,relative_humidity_2m,wind_speed_10m,weather_code' +
                '&daily=temperature_2m_max,temperature_2m_min,weather_code&timezone=auto&forecast_days=3';
            fetch(url).then(function (r) { return r.json(); }).then(function (d) {
                var c = d.current, w = wmo(c.weather_code), f = flight(c.weather_code, c.wind_speed_10m);
                var days = d.daily.time.map(function (t, i) {
                    return '<span>' + new Date(t).toLocaleDateString(undefined, { weekday: 'short' }) + ' ' + wmo(d.daily.weather_code[i])[0] + ' ' +
                        Math.round(d.daily.temperature_2m_max[i]) + '°/' + Math.round(d.daily.temperature_2m_min[i]) + '°</span>';
                }).join('');
                card.innerHTML =
                    '<div class="wc-city">' + s.name + ' <span class="wc-code">' + s.iata + '</span></div>' +
                    '<div class="wc-main"><span class="wc-icon">' + w[0] + '</span><span class="wc-temp">' + Math.round(c.temperature_2m) + '°C</span></div>' +
                    '<div class="wc-meta">' + w[1] + ' · 💧 ' + c.relative_humidity_2m + '% · 💨 ' + Math.round(c.wind_speed_10m) + ' km/h</div>' +
                    '<div class="mt-1"><span class="wc-flag ' + f[0] + '">' + f[1] + '</span></div>' +
                    '<div class="wc-days">' + days + '</div>';
            }).catch(function () {
                card.querySelector('.wc-meta').textContent = 'Weather unavailable right now';
            });
        });
    };
})(window.AF);

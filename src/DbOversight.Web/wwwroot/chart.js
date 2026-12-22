// Shows a chart's values at the pointer, or at a point chosen with the arrow keys. The chart itself is drawn by the
// server (MetricChart.razor); everything here is added to <body>, outside the elements Blazor updates.
(() => {
    const pad = (n) => String(n).padStart(2, '0');
    let tip, rule, active = null, at = 0;

    // The same text as ChartLayout.Format on the server.
    function format(value, unit) {
        if (unit === 'bytes') {
            const units = ['B', 'KB', 'MB', 'GB', 'TB'];
            let i = 0;
            while (value >= 1024 && i < units.length - 1) { value /= 1024; i++; }
            return `${value.toFixed(i === 0 ? 0 : 1)} ${units[i]}`;
        }
        if (unit === 'percent') return `${+value.toFixed(1)}%`;
        return Math.abs(value) >= 100 ? Math.round(value).toLocaleString('en-US') : String(+value.toFixed(2));
    }

    const linesOf = (svg) => [...svg.querySelectorAll('path[data-points]')].map((path, i) => ({
        name: path.dataset.name,
        key: i + 1,
        points: path.dataset.points.split(' ').filter(Boolean).map((p) => p.split(',').map(Number)),
    }));

    function nearest(points, seconds) {
        return points.reduce((best, p) => (Math.abs(p[0] - seconds) < Math.abs(best[0] - seconds) ? p : best));
    }

    function hide() {
        active = null;
        tip?.remove();
        rule?.remove();
    }

    function show(svg, seconds) {
        const lines = linesOf(svg).filter((l) => l.points.length > 0);
        if (lines.length === 0) return hide();
        if (!tip) {
            tip = Object.assign(document.createElement('div'), { className: 'chart-tip' });
            tip.setAttribute('role', 'status');
            rule = Object.assign(document.createElement('div'), { className: 'chart-rule' });
        }
        const { from, to, unit } = svg.dataset;
        at = nearest(lines[0].points, seconds)[0];
        active = svg;

        const when = new Date((Number(from) + at) * 1000);
        const time = document.createElement('div');
        time.textContent = `${pad(when.getHours())}:${pad(when.getMinutes())}:${pad(when.getSeconds())}`;
        tip.replaceChildren(time, ...lines.map((line) => {
            const row = document.createElement('div');
            if (line.name) {
                const key = document.createElement('i');
                key.className = `chart-key chart-key-${line.key}`;
                row.append(key);
            }
            const value = document.createElement('strong');
            value.textContent = format(nearest(line.points, at)[1], unit);
            row.append(value, line.name ? ` ${line.name}` : '');
            return row;
        }));
        document.body.append(rule, tip);

        const box = svg.getBoundingClientRect();
        const x = box.left + (at / Math.max(1, to - from)) * box.width;
        Object.assign(rule.style, { left: `${x}px`, top: `${box.top}px`, height: `${box.height}px` });
        const left = x + 12 + tip.offsetWidth > document.documentElement.clientWidth ? x - 12 - tip.offsetWidth : x + 12;
        Object.assign(tip.style, { left: `${Math.max(0, left)}px`, top: `${box.top}px` });
    }

    const chartAt = (target) => (target instanceof Element ? target.closest('.metric-chart svg') : null);

    document.addEventListener('pointermove', (e) => {
        const svg = chartAt(e.target);
        if (!svg) {
            if (active && active !== document.activeElement) hide();
            return;
        }
        const box = svg.getBoundingClientRect();
        show(svg, ((e.clientX - box.left) / box.width) * (svg.dataset.to - svg.dataset.from));
    });
    document.addEventListener('focusin', (e) => {
        const svg = chartAt(e.target);
        if (svg?.matches(':focus-visible')) show(svg, svg.dataset.to - svg.dataset.from);
    });
    document.addEventListener('focusout', hide);
    document.addEventListener('scroll', hide, { passive: true, capture: true });
    document.addEventListener('keydown', (e) => {
        const svg = chartAt(e.target);
        if (!svg) return;
        if (e.key === 'Escape') return hide();
        const step = { ArrowLeft: -1, ArrowRight: 1 }[e.key];
        const points = linesOf(svg).find((l) => l.points.length > 0)?.points ?? [];
        if (!step || points.length === 0) return;
        e.preventDefault();
        const index = active === svg ? points.indexOf(nearest(points, at)) : points.length - 1;
        show(svg, points[Math.min(points.length - 1, Math.max(0, index + step))][0]);
    });
})();

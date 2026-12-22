// Rewrites <time data-local-time="yyyy-MM-dd HH:mm"> from UTC to the browser's time zone.
// Blazor owns these elements and updates them in place, so only the text node's data is changed, and an
// observer converts again whenever Blazor writes a new value.
(() => {
    const pad = (n, width = 2) => String(n).padStart(width, '0');

    function convert(el) {
        const at = new Date(el.getAttribute('datetime'));
        const node = el.firstChild;
        if (!node || Number.isNaN(at.getTime())) return;
        const parts = {
            yyyy: pad(at.getFullYear(), 4), MM: pad(at.getMonth() + 1), dd: pad(at.getDate()),
            HH: pad(at.getHours()), mm: pad(at.getMinutes()), ss: pad(at.getSeconds()),
        };
        const text = el.dataset.localTime.replace(/yyyy|MM|dd|HH|mm|ss/g, (m) => parts[m]);
        if (node.data !== text) node.data = text;
    }

    const selector = 'time[data-local-time]';
    function convertIn(node) {
        const el = node.nodeType === Node.ELEMENT_NODE ? node : node.parentElement;
        if (!el) return;
        const own = el.closest(selector);
        if (own) convert(own);
        else el.querySelectorAll(selector).forEach(convert);
    }

    new MutationObserver((changes) => {
        for (const change of changes) {
            if (change.type === 'childList') change.addedNodes.forEach(convertIn);
            else convertIn(change.target);
        }
    }).observe(document.body, { subtree: true, childList: true, characterData: true, attributeFilter: ['datetime'] });
    convertIn(document.body);
})();

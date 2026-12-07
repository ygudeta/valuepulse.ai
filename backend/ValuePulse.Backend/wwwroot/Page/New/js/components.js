// --- START OF COMPLETE components.js ---

'use strict';

/**
 * Generates a standard UUID v4.
 * @returns {string} A new UUID.
 */
const uuidv4 = () => 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c => { const r = crypto.getRandomValues(new Uint8Array(1))[0] & 15; const v = c === 'x' ? r : (r & 0x3 | 0x8); return v.toString(16); });

/**
 * Main entry point for creating a complete agent message bubble.
 * It now reads directly from the `response.chunks` array, aligning with the new API standard.
 * @param {object} response - The conversation object from the backend, expected to have a `chunks` array.
 * @returns {HTMLElement|null} The complete agent message bubble article element, or null if invalid.
 */
const createAgentMessageBubble = (response) => {
    if (!response || !response.chunks || !Array.isArray(response.chunks) || response.chunks.length === 0) {
        console.error("Invalid response: Could not find a valid 'chunks' array to render.", response);
        return null;
    }

    const bubbleId = response.id || 'msg-' + uuidv4();
    const agentMessageContainer = document.createElement('article');
    agentMessageContainer.className = 'message-bubble agent-message-container flex items-start gap-3';
    agentMessageContainer.setAttribute('data-message-id', bubbleId);

    agentMessageContainer.innerHTML = `<div class="bg-sky-500 text-white rounded-full h-8 w-8 flex items-center justify-center font-bold text-sm flex-shrink-0">VP</div>`;

    const contentWrapper = document.createElement('div');
    contentWrapper.className = 'bg-zinc-50 dark:bg-zinc-800/70 rounded-xl2 shadow-soft flex-grow overflow-hidden';

    const contentBody = document.createElement('div');
    contentBody.className = 'divide-y divide-zinc-200 dark:divide-zinc-700';

    response.chunks.forEach(chunk => {
        const element = renderChunk(chunk, bubbleId);
        if (element) {
            contentBody.appendChild(element);
        }
    });

    contentWrapper.appendChild(contentBody);
    agentMessageContainer.appendChild(contentWrapper);
    return agentMessageContainer;
};

/**
 * A master rendering function that takes a single chunk object and returns its HTML element.
 * @param {object} chunk - A single chunk object (e.g., { type: 'html', data: '...' }).
 * @param {string} messageId - The ID of the parent message bubble, used for context.
 * @returns {HTMLElement|DocumentFragment} The rendered HTML element for the chunk.
 */
const renderChunk = (chunk, messageId) => {
    if (!chunk) return null;
    let element = null;
    switch (chunk.type) {
        case 'html':
        case 'markdown':
            element = createHtmlElement(chunk);
            break;
        case 'buttons':
            element = createButtonsElement(chunk);
            break;
        case 'cards':
            element = createCardsElement(chunk);
            break;
        case 'list':
            element = createListElement(chunk);
            break;
        case 'table':
            element = createTableElement(chunk, messageId);
            break;
        case 'chart':
            element = createChartElement(chunk);
            break;
        case 'sql':
            element = createSqlElement(chunk);
            break;
        case 'tabs':
            element = createTabsElement(chunk);
            break;
        case 'kpi':
            element = createKpiElement(chunk);
            break;
        case 'dashboard':
            element = createDashboardElement(chunk);
            break;
        default:
            console.warn(`Unsupported chunk type: ${chunk.type}`);
            element = createHtmlElement({ data: `Unsupported component type: ${chunk.type}` });
    }
    return element;
};

window.renderChunk = renderChunk;
console.log("components.js loaded, renderChunk exposed.");

// --- COMPONENT-SPECIFIC RENDERING FUNCTIONS ---

/** Renders an 'html' or 'markdown' chunk. */
const createHtmlElement = (chunk) => {
    const element = document.createElement('div');
    element.className = 'p-5 prose prose-sm dark:prose-invert max-w-none';
    if (chunk.title) {
        element.innerHTML += `<h3 class="text-base font-semibold mb-3 not-prose">${chunk.title}</h3>`;
    }
    element.innerHTML += chunk.data;
    return element;
};

/** [MODIFIED] Renders a 'buttons' chunk, now calling handleAction with the full action object. */
const createButtonsElement = (chunk) => {
    const items = chunk.data || [];
    if (!Array.isArray(items) || items.length === 0) return document.createDocumentFragment();

    const element = document.createElement('div');
    const justification = chunk.justify === 'right' ? 'justify-end' : 'justify-start';
    element.className = 'px-5 py-4';

    const itemsHtml = items.map(item => {
        if (!item.action) return '';
        // Safely stringify the action object to embed it directly in the onclick handler.
        const actionJson = JSON.stringify(item.action).replace(/"/g, '&quot;');
        const colorClass = item.color?.toLowerCase() === 'primary'
            ? 'bg-accent hover:brightness-110 text-white'
            : 'bg-zinc-100 dark:bg-zinc-700 hover:bg-sky-100 dark:hover:bg-sky-800/60';
        return `<button onclick='handleAction(${actionJson})' class="px-3 py-1.5 text-sm rounded-md transition-colors shadow-sm ${colorClass}">${item.html}</button>`;
    }).join('');

    element.innerHTML = `
        ${chunk.title ? `<h4 class="font-semibold text-sm mb-3">${chunk.title}</h4>` : ''}
        <div class="flex flex-wrap gap-2 ${justification}">${itemsHtml}</div>`;
    return element;
};

/** [MODIFIED] Renders a 'cards' chunk, now calling handleAction with the full action object. */
const createCardsElement = (chunk) => {
    const items = chunk.data || [];
    if (!Array.isArray(items) || items.length === 0) return document.createDocumentFragment();

    const element = document.createElement('div');
    element.className = 'px-5 py-4';
    const itemsHtml = items.map(item => {
        if (!item.action) return '';
        // Safely stringify the action object.
        const actionJson = JSON.stringify(item.action).replace(/"/g, '&quot;');
        return `<div onclick='handleAction(${actionJson})' class="cursor-pointer p-3 bg-zinc-100 dark:bg-zinc-700/50 rounded-lg hover:bg-sky-100 dark:hover:bg-sky-800/60 transition-colors shadow-sm">${item.html}</div>`;
    }).join('');
    element.innerHTML = `
        ${chunk.title ? `<h4 class="font-semibold text-sm mb-3">${chunk.title}</h4>` : ''}
        <div class="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-2">${itemsHtml}</div>`;
    return element;
};

/** Renders a 'list' chunk with potential nesting. */
const createListElement = (chunk) => {
    const items = chunk.data || [];
    if (!Array.isArray(items) || items.length === 0) return document.createDocumentFragment();

    const element = document.createElement('div');
    element.className = 'p-5';

    const listTag = chunk.style === 'decimal' ? 'ol' : 'ul';
    const listClass = chunk.style === 'decimal' ? 'list-decimal' : 'list-disc';

    let itemsHtml = '';
    items.forEach(item => {
        let nestedHtml = '';
        if (item.chunks && item.chunks.length > 0) {
            const fragment = document.createDocumentFragment();
            item.chunks.forEach(nestedChunk => fragment.appendChild(renderChunk(nestedChunk)));
            const tempDiv = document.createElement('div');
            tempDiv.appendChild(fragment);
            nestedHtml = `<div class="mt-2 pl-4">${tempDiv.innerHTML}</div>`;
        }
        itemsHtml += `<li>${item.html}${nestedHtml}</li>`;
    });

    element.innerHTML = `
        ${chunk.title ? `<h3 class="text-base font-semibold mb-3">${chunk.title}</h3>` : ''}
        <${listTag} class="prose prose-sm dark:prose-invert max-w-none ${listClass} pl-5 space-y-2">
            ${itemsHtml}
        </${listTag}>`;
    return element;
};

/** Renders an interactive 'table' chunk. */
const createTableElement = (chunk, messageId) => {
    // This function remains unchanged.
    const tableData = chunk.data;
    if (!tableData) return document.createDocumentFragment();
    const tableId = 'dt-' + uuidv4();
    const headers = tableData.columns || [];
    const rows = tableData.rows || [];
    const encodedSql = tableData.executedSql ? btoa(tableData.executedSql) : '';

    const headerHtml = headers.map(h => `<th class="relative group">${h}</th>`).join('');
    const rowsHtml = rows.map(row => `<tr>${(row || []).map(cell => `<td>${cell ?? ''}</td>`).join('')}</tr>`).join('');

    const element = document.createElement('div');
    element.className = 'p-5';
    element.innerHTML = `
        ${chunk.title ? `<h3 class="text-base font-semibold mb-3">${chunk.title}</h3>` : ''}
        <div class="datatable-wrapper-custom" data-table-id="${tableId}" data-sql="${encodedSql}">
            <div class="datatable-body-scroll"><table class="min-w-full text-sm datatable-init"><thead><tr>${headerHtml}</tr></thead><tbody>${rowsHtml}</tbody></table></div>
            <div id="dt-controls-${tableId}" class="flex items-center justify-between gap-2 mt-4 px-1"><div class="text-xs text-zinc-500 dt-page-info"></div><div class="flex items-center gap-2"><label class="text-xs text-zinc-500">Rows:</label><select class="dt-page-size text-xs rounded border border-zinc-300 dark:border-zinc-700 bg-transparent px-2 py-1" data-table-id="${tableId}"><option value="5">5</option><option value="10">10</option><option value="25">25</option><option value="50">50</option></select><button class="dt-prev-page px-2 py-1 text-xs rounded border border-zinc-300 dark:border-zinc-700 disabled:opacity-50" data-table-id="${tableId}">Prev</button><button class="dt-next-page px-2 py-1 text-xs rounded border border-zinc-300 dark:border-zinc-700 disabled:opacity-50" data-table-id="${tableId}">Next</button></div></div>
        </div>`;
    return element;
};

/** Renders a 'chart' chunk. */
//const createChartElement = (chunk) => {
//    // This function remains unchanged.
//    const chartId = 'chart-' + uuidv4();
//    //const option = chunk.data?.option || {};
//    const option = chunk.data || {};

//    const safeChartOptions = JSON.stringify(option).replace(/"/g, '&quot;');

//    const element = document.createElement('div');
//    element.className = 'p-5';
//    element.innerHTML = `
//        ${chunk.title ? `<h3 class="text-base font-semibold mb-3">${chunk.title}</h3>` : ''}
//        <div id="${chartId}" class="w-full h-80 echart-init" data-chart-option="${safeChartOptions}"></div>`;
//    return element;
//};

//const createChartElement = (chunk) => {
//    const chartId = 'chart-' + uuidv4();
//    const option = chunk.data || {};
//    const safeChartOptions = JSON.stringify(option).replace(/"/g, '&quot;');

//    // 1. Create the chart's main container. This will be the root element.
//    const element = document.createElement('div');

//    // 2. Combine all necessary classes onto this single element.
//    //  - 'p-5': Applies the padding directly.
//    //  - 'flex flex-col h-full': Makes it a full-height flex container to correctly hold the title and the chart canvas.
//    element.className = 'p-5 flex flex-col h-full';

//    let titleHtml = chunk.title ? `<h3 class="text-base font-semibold mb-3 flex-shrink-0">${chunk.title}</h3>` : '';

//    // 3. Create the div that ECharts will actually attach to.
//    //  - 'flex-grow': This is the key. It tells this div to take up all available space.
//    //  - 'echart-init': The class our initializer looks for.
//    let chartDivHtml = `<div id="${chartId}" class="w-full flex-grow echart-init" data-chart-option="${safeChartOptions}"></div>`;

//    element.innerHTML = titleHtml + chartDivHtml;

//    return element;
//};

const createChartElement = (chunk) => {
    const chartId = 'chart-' + uuidv4();
    const option = chunk.data || {};
    const safeChartOptions = JSON.stringify(option).replace(/"/g, '&quot;');

    // 1. Main Wrapper: Must be full height/width
    const element = document.createElement('div');
    element.className = 'w-full h-full flex flex-col p-4';

    // 2. Inner Chart Div: flex-grow is key here
    const chartDiv = `<div id="${chartId}" class="flex-grow w-full h-full min-h-0 echart-init" data-chart-option="${safeChartOptions}"></div>`;

    element.innerHTML = chartDiv;
    return element;
};

/** Renders an 'sql' chunk with nested chunks. */
const createSqlElement = (chunk) => {
    // This function remains unchanged.
    const element = document.createElement('div');
    element.className = 'p-5';

    const sqlHtml = `<pre class="rounded-lg sql-scroll"><code class="language-sql">${chunk.data.replace(/</g, "&lt;")}</code></pre>`;

    let chunksHtml = '';
    if (chunk.chunks && chunk.chunks.length > 0) {
        const fragment = document.createDocumentFragment();
        chunk.chunks.forEach(nestedChunk => {
            const nestedElem = renderChunk(nestedChunk);
            if (nestedElem && nestedElem.nodeType === Node.ELEMENT_NODE) {
                nestedElem.style.padding = '0';
                nestedElem.style.marginTop = '0.75rem';
                fragment.appendChild(nestedElem);
            }
        });
        const tempDiv = document.createElement('div');
        tempDiv.appendChild(fragment);
        chunksHtml = tempDiv.innerHTML;
    }

    element.innerHTML = `
        ${chunk.title ? `<h4 class="font-semibold text-sm mb-2">${chunk.title}</h4>` : ''}
        ${sqlHtml}
        ${chunksHtml}`;
    return element;
};

/** Renders a 'tabs' chunk. */
const createTabsElement = (chunk) => {
    // This function remains unchanged.
    const tabs = chunk.data || [];
    if (!Array.isArray(tabs) || tabs.length === 0) return document.createDocumentFragment();

    const tabsId = 'tabs-' + uuidv4();
    const element = document.createElement('div');
    element.className = 'p-5';

    const tabButtonsHtml = tabs.map((tab, index) =>
        `<button data-tab-target="#${tabsId}-panel-${index}" class="viz-tab ${index === 0 ? 'active' : ''}">${tab.title || `Tab ${index + 1}`}</button>`
    ).join('');

    const tabPanelsHtml = tabs.map((tab, index) => {
        const panelContentElement = renderChunk(tab);
        const panelContent = panelContentElement ? panelContentElement.innerHTML : '';
        return `<div id="${tabsId}-panel-${index}" class="viz-panel ${index > 0 ? 'hidden' : ''}">${panelContent}</div>`;
    }).join('');

    element.innerHTML = `
        ${chunk.title ? `<h3 class="text-base font-semibold mb-3">${chunk.title}</h3>` : ''}
        <div class="border-b border-zinc-200 dark:border-zinc-700">
            <nav class="flex space-x-4 -mb-px" aria-label="Tabs">${tabButtonsHtml}</nav>
        </div>
        <div class="pt-2">${tabPanelsHtml}</div>`;

    setTimeout(() => {
        element.querySelectorAll('.viz-tab').forEach(tab => {
            tab.addEventListener('click', (e) => {
                element.querySelectorAll('.viz-tab').forEach(t => t.classList.remove('active'));
                element.querySelectorAll('.viz-panel').forEach(p => p.classList.add('hidden'));
                e.currentTarget.classList.add('active');
                const targetPanel = element.querySelector(e.currentTarget.dataset.tabTarget);
                if (targetPanel) targetPanel.classList.remove('hidden');
            });
        });
    }, 0);

    return element;
};

/** Renders a 'dashboard' chunk as a grid of other components. */
const createDashboardElement = (chunk) => {
    const items = chunk.data || [];
    if (!Array.isArray(items) || items.length === 0) return document.createDocumentFragment();

    const element = document.createElement('div');
    element.className = 'p-5';

    const gridContainer = document.createElement('div');
    gridContainer.className = 'grid grid-cols-1 lg:grid-cols-2 gap-4';

    items.forEach(itemChunk => {
        const componentElement = renderChunk(itemChunk);
        if (componentElement) {
            const cardWrapper = document.createElement('div');
            cardWrapper.className = 'bg-white dark:bg-zinc-900/50 rounded-xl shadow-md overflow-hidden';
            cardWrapper.appendChild(componentElement);
            gridContainer.appendChild(cardWrapper);
        }
    });

    element.innerHTML = chunk.title ? `<h3 class="text-lg font-semibold mb-4">${chunk.title}</h3>` : '';
    element.appendChild(gridContainer);

    return element;
};

/** Renders a 'kpi' chunk. */
const createKpiElement = (chunk) => { 
    const element = document.createElement('div');
    element.className = 'p-5';
    const kpiData = chunk.data;
    const formattedValue = typeof kpiData.value === 'number'
        ? kpiData.value.toLocaleString(undefined, { maximumFractionDigits: 2 })
        : (kpiData.value ?? 'N/A');
    element.innerHTML = `
        <div class="text-center p-4 rounded-lg bg-zinc-100 dark:bg-zinc-800">
            <p class="text-sm text-zinc-600 dark:text-zinc-400 mb-1">${chunk.title || kpiData.title || 'KPI'}</p>
            <p class="text-3xl font-bold">${formattedValue}</p>
        </div>`;
    return element;
}
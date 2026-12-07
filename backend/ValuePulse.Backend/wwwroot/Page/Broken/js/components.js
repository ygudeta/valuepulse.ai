'use strict';
// a value inside a '…' JS string in an inline handler (onclick="f('…')"): escaped for JS, then for the HTML attribute
function jsAttr(s) { return String(s ?? '').replace(/[\\'"\n\r\u2028\u2029<>&]/g, (c) => ({ '\\': '\\\\', "'": "\\'", '"': '&quot;', '\n': '\\n', '\r': '\\r', '\u2028': '\\u2028', '\u2029': '\\u2029', '<': '&lt;', '>': '&gt;', '&': '&amp;' })[c]); }

const uuidv4 = () => 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c => { const r = crypto.getRandomValues(new Uint8Array(1))[0] & 15; const v = c === 'x' ? r : (r & 0x3 | 0x8); return v.toString(16); });


const createAgentMessageBubble = (response) => {
    console.log("Creating agent message bubble with response:", response);
    if (!response || !response.modalities || response.modalities.length === 0) return null;
    const bubbleId = response.messageId || 'msg-' + uuidv4(); // Use messageId from backend if available
    const agentMessageContainer = document.createElement('article');
    agentMessageContainer.className = 'message-bubble agent-message-container flex items-start gap-3';
    agentMessageContainer.setAttribute('data-message-id', bubbleId);

    const contentWrapper = document.createElement('div');
    contentWrapper.className = 'bg-zinc-50 dark:bg-zinc-800/70 rounded-xl2 shadow-soft flex-grow overflow-hidden';

    const contentBody = document.createElement('div');
    response.modalities.forEach(modality => {
        let element = null;
        // FIX: The property from the backend is now 'type' (camelCase).
        switch (modality.type) {
            case 'data_visualization': element = createDataVisualizationElement(modality.data, bubbleId); break;
            case 'html': element = createHtmlElement(modality.data); break;
            case 'kpi': element = createKpiElement(modality.data); break;
            case 'table': element = createTableElement(modality.data, bubbleId); break;
            case 'chart': element = createChartElement(modality.data); break;
            case 'dashboard': element = createDashboardElement(modality.data); break;
            // FIX: Accessing properties on 'data' with camelCase.
            case 'sql_details': element = createSqlDetailsElement(modality.data.sql, modality.data.executionTimeMs); break;
            case 'suggestions': element = createSuggestionsElement(modality.data, modality.title); break;
            case 'kpi_comparison': element = createKpiComparisonCard(modality.data); break;
            case 'forecast_chart': element = createForecastChartElement(modality.data); break;
            case 'data_quality_warnings': element = createDataQualityWarningElement(modality.data); break;
            case 'anomaly_findings': element = createAnomalyFindingsElement(modality.data); break;
            case 'root_cause_finding': element = createRootCauseElement(modality.data); break;
            case 'glossary_entry': element = createGlossaryEntryElement(modality.data); break;
            case 'table_list': element = createTableListElement(modality.data); break;
            case 'table_schema': element = createTableSchemaElement(modality.data); break;
            case 'profile_summary': element = createProfileSummaryElement(modality.data); break;
        }
        if (element) contentBody.appendChild(element);
    });

    contentWrapper.appendChild(contentBody);
    agentMessageContainer.innerHTML = `<div class="bg-sky-500 text-white rounded-full h-8 w-8 flex items-center justify-center font-bold text-sm flex-shrink-0">VP</div>`;
    agentMessageContainer.appendChild(contentWrapper);
    return agentMessageContainer;
};

// --- All other create...Element functions go below ---

const createKpiElement = (data) => {
    const element = document.createElement('div');
    element.className = 'p-5';
    const formattedValue = typeof data.value === 'number' ? data.value.toLocaleString() : (data.value ?? 'N/A');
    element.innerHTML = `
        <div class="text-center p-4 rounded-lg bg-zinc-100 dark:bg-zinc-800">
            <p class="text-sm text-zinc-600 dark:text-zinc-400 mb-1">${data.title || 'KPI'}</p>
            <p class="text-3xl font-bold">${formattedValue}</p>
        </div>`;
    return element;
};

const createHtmlElement = (data) => {
    const element = document.createElement('div');
    element.className = 'px-5 py-4 prose prose-sm dark:prose-invert max-w-none';
    element.innerHTML = data;
    return element;
};

const createDashboardElement = (data) => {
    const element = document.createElement('div');
    element.className = 'p-5 grid grid-cols-1 lg:grid-cols-2 gap-6 bg-zinc-100 dark:bg-zinc-800';

    (data || []).forEach(item => {
        const card = document.createElement('div');
        card.className = 'dashboard-card flex flex-col bg-white dark:bg-zinc-900/70 border border-zinc-200 dark:border-zinc-700 rounded-lg shadow-md overflow-hidden';
        card.setAttribute("data-type", item.type);

        const header = document.createElement("div");
        header.className = "flex justify-between items-center p-4 bg-zinc-50 dark:bg-zinc-800 border-b border-zinc-200 dark:border-zinc-700";

        const title = document.createElement("h3");
        title.className = "text-base font-semibold";
        title.innerText = item.title || 'Untitled';
        header.appendChild(title);

        const closeBtn = document.createElement("button");
        closeBtn.className = "close-btn hidden text-zinc-500 hover:text-zinc-700 dark:hover:text-zinc-300";
        closeBtn.innerHTML = "✕";
        header.appendChild(closeBtn);

        card.appendChild(header);

        const contentData = item.data || item;
        let cardContentElement = null;
        switch (item.type) {
            case 'table': cardContentElement = createTableElement(contentData, null); break;
            case 'chart': cardContentElement = createChartElement(contentData); break;
            case 'kpi': cardContentElement = createKpiElement(contentData); break;
            case 'kpi_comparison': cardContentElement = createKpiComparisonCard(contentData); break;
        }

        if (cardContentElement) {
            cardContentElement.classList.remove('px-5', 'py-4', 'border-t', 'border-zinc-200', 'dark:border-zinc-700');
            cardContentElement.style.padding = '1rem';
            card.appendChild(cardContentElement);
        } else {
            card.innerHTML += `<div class="p-4 text-sm text-zinc-500">Content type '${item.type}' is not supported in dashboards.</div>`;
        }

        card.addEventListener("click", (e) => {
            if (e.target === closeBtn) return;
            card.classList.add("expanded");
            closeBtn.classList.remove("hidden");
        });

        closeBtn.addEventListener("click", (e) => {
            e.stopPropagation();
            card.classList.remove("expanded");
            closeBtn.classList.add("hidden");
        });

        element.appendChild(card);
    });

    return element;
};

const createDataVisualizationElement = (data, messageId) => {
    const componentId = 'viz-' + uuidv4();
    const element = document.createElement('div');
    element.className = 'data-visualization-container';

    // FIX: Accessing 'title' (camelCase).
    const displayTitle = data.title || 'Analysis Result';
    const titleHtml = `<h3 class="text-base font-semibold px-5 pt-4">${displayTitle}</h3>`;

    const tabsHtml = `
        <div class="px-5 border-b border-zinc-200 dark:border-zinc-700">
            <nav class="flex space-x-4" aria-label="Tabs">
                <button data-target="#chart-panel-${componentId}" class="viz-tab active">Chart</button>
                <button data-target="#table-panel-${componentId}" class="viz-tab">Table</button>
            </nav>
        </div>`;

    const chartId = 'chart-' + componentId;

    // FIX: Accessing 'chartOptions' (camelCase).
    const chartOption = data.chartOptions.option ? data.chartOptions.option : {};
    console.log("Chart option:", chartOption);
    const safeChartOptions = JSON.stringify(chartOption)
        .replace(/&/g, '&amp;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;');

    const chartPanelHtml = `
    <div id="chart-panel-${componentId}" class="viz-panel p-5">
        <div id="${chartId}" class="w-full h-80 echart-init"
             data-chart-option="${safeChartOptions}"
             data-initialized="false"
             data-message-id="${messageId}">
        </div>
    </div>`;

    // FIX: Accessing 'tableData' and 'executedSql' (camelCase).
    const tableElement = createTableElement(data.tableData, messageId, data.executedSql);
    const tablePanelHtml = `<div id="table-panel-${componentId}" class="viz-panel hidden">${tableElement.innerHTML}</div>`;

    // FIX: Accessing 'executedSql' and 'executionTimeMs' (camelCase).
    const sqlDetailsElement = createSqlDetailsElement(data.executedSql, data.executionTimeMs);

    element.innerHTML = titleHtml + tabsHtml + chartPanelHtml + tablePanelHtml;
    element.appendChild(sqlDetailsElement);

    element.querySelectorAll('.viz-tab').forEach(tab => {
        tab.addEventListener('click', (e) => {
            element.querySelectorAll('.viz-tab').forEach(t => t.classList.remove('active'));
            element.querySelectorAll('.viz-panel').forEach(p => p.classList.add('hidden'));

            e.currentTarget.classList.add('active');
            const targetPanel = element.querySelector(e.currentTarget.dataset.target);
            if (targetPanel) {
                targetPanel.classList.remove('hidden');

                const chartContainer = targetPanel.querySelector('.echart-init');
                if (chartContainer && chartContainer.dataset.initialized === 'false') {
                    window.initializeChart(chartContainer);
                    chartContainer.dataset.initialized = 'true';
                }
            }
        });
    });

    return element;
};

const createTableElement = (data, messageId, sqlOverride = null) => {
    if (!data) return document.createElement('div');
    const tableId = 'dt-' + uuidv4();
    const parentContextId = messageId || null;
    // FIX: Accessing 'columns' and 'rows' (camelCase).
    const headers = data.columns || [];
    const rows = data.rows || [];
    // FIX: Accessing 'executedSql' (camelCase).
    const executedSql = sqlOverride || data.executedSql || '';
    const encodedSql = btoa(executedSql);
    const headerHtml = headers.map(h => `
        <th class="relative">
            <div class="flex items-center w-full">
                <span>${h.replace(/</g, "&lt;")}</span>
                ${encodedSql && parentContextId ? `<div class="p-1 -m-1 ml-auto" onclick="toggleFilterMenu(event, '${jsAttr(h)}', '${encodedSql}', '${parentContextId}')">
                    <svg xmlns="http://www.w3.org/2000/svg" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" class="filter-icon"><polygon points="22 3 2 3 10 12.46 10 19 14 21 14 12.46 22 3"></polygon></svg>
                </div>` : ''}
            </div>
        </th>`).join('');
    const rowsHtml = rows.map(row => `<tr>${(row || []).map(cell => `<td>${cell ?? ''}</td>`).join('')}</tr>`).join('');
    const element = document.createElement('div');
    element.className = 'px-5 py-4 border-t border-zinc-200 dark:border-zinc-700';
    element.innerHTML = `
        <div class="datatable-wrapper-custom" data-table-id="${tableId}">
            <div class="datatable-body-scroll">
                <table class="min-w-full text-sm datatable-init">
                    <thead><tr>${headerHtml}</tr></thead>
                    <tbody>${rowsHtml}</tbody>
                </table>
            </div>
            <div id="dt-controls-${tableId}" class="flex items-center justify-between gap-2 mt-4 px-1">
                <div class="text-xs text-zinc-500 dt-page-info"></div>
                <div class="flex items-center gap-2">
                    <label class="text-xs text-zinc-500">Rows:</label>
                    <select class="dt-page-size text-xs rounded border border-zinc-300 dark:border-zinc-700 bg-transparent px-2 py-1" data-table-id="${tableId}"><option value="5">5</option><option value="10">10</option><option value="25">25</option><option value="50">50</option></select>
                    <button class="dt-prev-page px-2 py-1 text-xs rounded border border-zinc-300 dark:border-zinc-700 disabled:opacity-50" data-table-id="${tableId}">Prev</button>
                    <button class="dt-next-page px-2 py-1 text-xs rounded border border-zinc-300 dark:border-zinc-700 disabled:opacity-50" data-table-id="${tableId}">Next</button>
                </div>
            </div>
        </div>`;
    return element;
};

const createChartElement = (data) => {
    const chartId = 'chart-' + uuidv4();
    const option = data.option || data;
    const safeChartOptions = JSON.stringify(option)
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');

    const element = document.createElement('div');
    element.className = 'px-5 py-4 border-t border-zinc-200 dark:border-zinc-700';
    element.innerHTML = `
        <div id="${chartId}" class="w-full h-72 echart-init" 
             data-chart-option="${safeChartOptions}">
        </div>`;
    return element;
};

const createSqlDetailsElement = (sql, executionTimeMs) => {
    if (!sql || sql.trim() === '') {
        return document.createDocumentFragment();
    }

    const codeId = 'sql-' + uuidv4();
    const element = document.createElement('div');
    element.className = 'px-5 pb-4 border-t border-zinc-200 dark:border-zinc-700';

    const hasExecutionTime = typeof executionTimeMs === 'number' && executionTimeMs > 0;
    const timeString = hasExecutionTime
        ? (executionTimeMs < 1000 ? `${executionTimeMs.toFixed(0)} ms` : `${(executionTimeMs / 1000.0).toFixed(2)} s`)
        : "";

    const timeHtml = hasExecutionTime
        ? `<span class="font-normal text-zinc-500">(${timeString})</span>`
        : '';

    element.innerHTML = `
        <div class="mt-4">
            <h4 class="mb-2 font-semibold text-sm">SQL Used ${timeHtml}</h4>
            <pre class="rounded-lg sql-scroll"><button class="copy-btn" data-copy="#${codeId}">Copy</button><code id="${codeId}" class="language-sql">${sql.replace(/</g, "&lt;")}</code></pre>
        </div>`;
    return element;
};

const createSuggestionsElement = (data, title = "Suggested Next Steps") => {
    const suggestions = Array.isArray(data) ? data : data.suggestions || [];
    if (!suggestions || suggestions.length === 0) return document.createElement('div');
    const element = document.createElement('div');
    element.className = 'px-5 py-4 border-t border-zinc-200 dark:border-zinc-700';
    const itemsHtml = suggestions.map(item => {
        // FIX: Accessing 'displayText' and 'payload' (camelCase).
        const text = typeof item === 'string' ? item : item.displayText || item.payload;
        const payload = typeof item === 'string' ? item : item.payload || item.payload;
        const escapedPayload = jsAttr(payload);
        return `<button onclick="sendMessage('${escapedPayload}')" class="px-3 py-1.5 bg-zinc-100 dark:bg-zinc-700 text-sm rounded-full hover:bg-sky-100 dark:hover:bg-sky-800/60 transition-colors shadow-sm">${text}</button>`;
    }).join('');
    element.innerHTML = `<h4 class="font-semibold text-sm mb-3">${title || 'Suggested Next Steps'}</h4><div class="flex flex-wrap gap-2">${itemsHtml}</div>`;
    return element;
};

const createKpiComparisonCard = (data) => {
    const element = document.createElement('div');
    element.className = 'p-5';
    // FIX: Accessing 'percentageChange' (camelCase).
    const isUp = data.percentageChange >= 0;
    const icon = isUp
        ? `<svg class="w-5 h-5" fill="currentColor" viewBox="0 0 20 20"><path fill-rule="evenodd" d="M10 17a.75.75 0 01-.75-.75V5.612L6.22 8.78a.75.75 0 11-1.06-1.06l4.25-4.25a.75.75 0 011.06 0l4.25 4.25a.75.75 0 11-1.06 1.06L10.75 5.612V16.25A.75.75 0 0110 17z" clip-rule="evenodd"></path></svg>`
        : `<svg class="w-5 h-5" fill="currentColor" viewBox="0 0 20 20"><path fill-rule="evenodd" d="M10 3a.75.75 0 01.75.75v10.638l3.03-3.174a.75.75 0 111.06 1.06l-4.25 4.25a.75.75 0 01-1.06 0L5.47 11.278a.75.75 0 111.06-1.06l3.03 3.174V3.75A.75.75 0 0110 3z" clip-rule="evenodd"></path></svg>`;
    element.innerHTML = `
        <div class="text-center p-4 rounded-lg bg-zinc-100 dark:bg-zinc-800">
            // FIX: Accessing 'currentValue', 'percentageChange', 'previousValue', 'summary' (camelCase).
            <p class="text-3xl font-bold">${data.currentValue.toLocaleString(undefined, { maximumFractionDigits: 2 })}</p>
            <div class="flex items-center justify-center mt-1 ${isUp ? 'kpi-comparison-up' : 'kpi-comparison-down'}">
                ${icon}
                <span class="font-semibold text-lg ml-1">${Math.abs(data.percentageChange).toFixed(1)}%</span>
            </div>
            <p class="text-xs text-zinc-500 dark:text-zinc-400 mt-1">vs. ${data.previousValue.toLocaleString(undefined, { maximumFractionDigits: 2 })}</p>
            <p class="text-sm mt-3">${data.summary}</p>
        </div>`;
    return element;
};

const createForecastChartElement = (data) => {
    const chartId = 'chart-' + uuidv4();
    // FIX: Accessing 'historicalData' and 'forecastedData' (camelCase).
    const historicalDates = Object.keys(data.historicalData);
    const forecastDates = Object.keys(data.forecastedData);
    const allDates = [...new Set([...historicalDates, ...forecastDates])].sort((a, b) => new Date(a) - new Date(b));
    const option = {
        tooltip: { trigger: 'axis' },
        legend: { data: ['Historical', 'Forecast'], top: 'bottom' },
        xAxis: { type: 'category', data: allDates.map(d => new Date(d).toLocaleDateString()) },
        yAxis: { type: 'value' },
        series: [
            // FIX: Accessing 'historicalData' and 'forecastedData' (camelCase).
            { name: 'Historical', type: 'line', data: allDates.map(d => data.historicalData[d] || null) },
            { name: 'Forecast', type: 'line', lineStyle: { type: 'dashed' }, data: allDates.map(d => data.forecastedData[d] || null) }
        ]
    };
    const safeChartOptions = JSON.stringify(option)
        .replace(/&/g, '&amp;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;');
    const element = document.createElement('div');
    element.className = 'px-5 py-4 border-t border-zinc-200 dark:border-zinc-700';
    element.innerHTML = `<div id="${chartId}" class="w-full h-72 echart-init" data-chart-option="${safeChartOptions}"></div>`;
    return element;
};

const createDataQualityWarningElement = (data) => {
    const element = document.createElement('div');
    element.className = 'p-5';
    // FIX: Accessing 'columnName' (camelCase).
    const warningsHtml = data.map(w => `<p class="text-sm"><strong>${w.columnName}:</strong> ${w.message}</p>`).join('');
    element.innerHTML = `<div class="data-quality-warning"><h4 class="font-bold text-sm mb-2">Data Quality Notice</h4><div class="space-y-1">${warningsHtml}</div></div>`;
    return element;
};

const createRootCauseElement = (data) => {
    const element = document.createElement('div');
    element.className = 'p-5 border-t border-zinc-200 dark:border-zinc-700';
    // FIX: Accessing 'topDriver' and 'supportingData' (camelCase).
    const supportingDataHtml = data.topDriver && data.topDriver.supportingData ? createTableElement(data.topDriver.supportingData, null).innerHTML : '';
    element.innerHTML = `
        <div class="bg-zinc-100 dark:bg-zinc-800 p-4 rounded-lg">
            <h4 class="font-semibold text-zinc-800 dark:text-zinc-200">Root Cause Analysis</h4>
            // FIX: Accessing 'summary' (camelCase).
            <p class="mt-2 text-sm">${data.summary}</p>
            ${supportingDataHtml ? `
            <div class="mt-4 border border-zinc-200 dark:border-zinc-700 rounded-lg overflow-hidden">
                <div class="accordion-header p-3 cursor-pointer flex justify-between items-center bg-zinc-200 dark:bg-zinc-700/50">
                    <span class="text-xs font-semibold">Show Supporting Data</span>
                    <svg class="accordion-arrow w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M9 5l7 7-7 7"></path></svg>
                </div>
                <div class="accordion-content">${supportingDataHtml}</div>
            </div>` : ''}
        </div>`;
    return element;
};

const createGlossaryEntryElement = (data) => {
    const element = document.createElement('div');
    element.className = 'p-5 border-t border-zinc-200 dark:border-zinc-700';
    // FIX: Accessing all properties with camelCase.
    element.innerHTML = `
        <div class="bg-zinc-100 dark:bg-zinc-800 p-4 rounded-lg">
            <h4 class="text-md font-semibold">${data.term} <span class="text-xs font-normal text-zinc-500 dark:text-zinc-400">(${data.type})</span></h4>
            ${data.parentTable ? `<p class="text-xs text-zinc-500">From table: ${data.parentTable}</p>` : ''}
            <p class="mt-2 text-sm">${data.definition}</p>
            ${data.technicalDetails ? `<p class="mt-2 text-xs text-zinc-500 font-mono">${data.technicalDetails}</p>` : ''}
        </div>`;
    return element;
};

const createSavedAnalysesElement = (data) => {
    const suggestions = data.map(name => `Run saved analysis: '${name}'`);
    return createSuggestionsElement(suggestions, "Your Saved Analyses");
};

const createTableListElement = (data) => {
    const element = document.createElement('div');
    element.className = 'p-5';
    // FIX: Accessing all properties with camelCase.
    const cardsHtml = data.tables.map(table => `
        <div class="border border-zinc-200 dark:border-zinc-700 rounded-lg p-3">
            <p class="font-semibold text-sky-600 dark:text-sky-400">${table.friendlyName}</p>
            <p class="text-xs text-zinc-500 font-mono mb-2">${table.actualName}</p>
            <p class="text-sm text-zinc-700 dark:text-zinc-300 mb-3">${table.description}</p>
            <div class="flex gap-2">
                <button onclick="sendMessage('Describe the table ${jsAttr(table.actualName)}')" class="px-3 py-1 bg-zinc-100 dark:bg-zinc-700 text-xs rounded-full hover:bg-sky-100 dark:hover:bg-sky-800/60">View Schema</button>
                <button onclick="sendMessage('Profile the table ${jsAttr(table.actualName)}')" class="px-3 py-1 bg-zinc-100 dark:bg-zinc-700 text-xs rounded-full hover:bg-sky-100 dark:hover:bg-sky-800/60">Profile Data</button>
            </div>
        </div>
    `).join('');
    element.innerHTML = `<div class="space-y-3">${cardsHtml}</div>`;
    return element;
};

const createTableSchemaElement = (data) => {
    const element = document.createElement('div');
    element.className = 'p-5';
    // FIX: Accessing all properties with camelCase.
    const columnsHtml = data.columns.map(col => `
        <li class="py-2 border-b border-zinc-200 dark:border-zinc-700 last:border-b-0">
            <div class="flex items-baseline gap-2">
                <span class="font-semibold text-zinc-800 dark:text-zinc-200">${col.friendlyName}</span>
                <span class="text-xs font-mono text-zinc-500">${col.actualName}</span>
                <span class="ml-auto text-xs font-mono text-sky-600 dark:text-sky-400">${col.dataType}</span>
            </div>
            <p class="text-sm text-zinc-600 dark:text-zinc-400 mt-1">${col.description}</p>
        </li>
    `).join('');
    element.innerHTML = `<ul class="divide-y divide-zinc-200 dark:divide-zinc-700">${columnsHtml}</ul>`;
    return element;
};

const createProfileSummaryElement = (data) => {
    const element = document.createElement('div');
    element.className = 'p-5';
    // FIX: Accessing all properties with camelCase.
    const profilesHtml = data.columnProfiles.map(p => `
        <div class="py-2">
            <p class="font-semibold">${p.columnName} <span class="text-xs font-mono text-sky-600 dark:text-sky-400">${p.dataType}</span></p>
            <div class="grid grid-cols-2 sm:grid-cols-4 gap-2 text-xs mt-2">
                <div class="bg-zinc-100 dark:bg-zinc-800 p-2 rounded"><strong>Nulls:</strong> ${p.nullCount ?? 'N/A'}</div>
                <div class="bg-zinc-100 dark:bg-zinc-800 p-2 rounded"><strong>Distinct:</strong> ${p.distinctValues ?? 'N/A'}</div>
                <div class="bg-zinc-100 dark:bg-zinc-800 p-2 rounded"><strong>Min:</strong> ${p.minValue ?? 'N/A'}</div>
                <div class="bg-zinc-100 dark:bg-zinc-800 p-2 rounded"><strong>Max:</strong> ${p.maxValue ?? 'N/A'}</div>
            </div>
        </div>
    `).join('');
    element.innerHTML = `<div class="space-y-3">${profilesHtml}</div>`;
    return element;
};

const createAnomalyFindingsElement = (data) => {
    const element = document.createElement('div');
    element.className = 'p-5';
    // FIX: Accessing all properties with camelCase.
    const findingsHtml = data.map(f => `
        <li class="p-3 bg-zinc-100 dark:bg-zinc-800 rounded-lg">
            <p><strong class="text-sky-600 dark:text-sky-400">${f.dataPoint}</strong> showed an anomalous value of <strong>${f.value.toLocaleString()}</strong>.</p>
            <p class="text-xs text-zinc-600 dark:text-zinc-400 mt-1">${f.reason}</p>
        </li>
    `).join('');
    element.innerHTML = `<ul class="space-y-2">${findingsHtml}</ul>`;
    return element;
};
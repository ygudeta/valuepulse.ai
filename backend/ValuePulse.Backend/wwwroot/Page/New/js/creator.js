'use strict';

// Utility for session ID
const generateUUID = () => {
    return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, function (c) {
        var r = crypto.getRandomValues(new Uint8Array(1))[0] & 15, v = c == 'x' ? r : (r & 0x3 | 0x8);
        return v.toString(16);
    });
};

const convertStringsToNumbers = (obj) => {
    if (typeof obj === 'object' && obj !== null) {
        for (const key in obj) {
            const value = obj[key];
            if (typeof value === 'string' && !isNaN(value) && value.trim() !== '') {
                obj[key] = Number(value);
            } else if (typeof value === 'object') {
                convertStringsToNumbers(value);
            }
        }
    }
    return obj;
};

document.addEventListener('DOMContentLoaded', function () {

    const dashboardContainer = document.getElementById('dashboard-container');
    const promptInput = document.getElementById('prompt-input');
    const generateBtn = document.getElementById('generate-btn');

    // NEW BUTTONS
    const saveBoardBtn = document.getElementById('save-board-btn');
    const addWidgetBtn = document.getElementById('add-widget-btn');

    const flowStateContainer = document.getElementById('flow-state-container');

    // Config Panel Elements
    const configPanelContainer = document.getElementById('config-panel-container');
    const closePanelBtn = document.getElementById('close-panel-btn');
    const applyChangesBtn = document.getElementById('apply-changes-btn');
    const configWidgetName = document.getElementById('config-widget-name');
    const configWidgetType = document.getElementById('config-widget-type');
    const configPillsX = document.getElementById('config-pills-x');
    const configPillsY = document.getElementById('config-pills-y');
    const configAddXDropdown = document.getElementById('config-add-x');
    const configAddYDropdown = document.getElementById('config-add-y');

    let sessionId = localStorage.getItem("dashboard_creator_sessionId") || generateUUID();
    //let sessionId = 'vp_d222ce45-164a-4584-afaa-e50707a56d22';
    localStorage.setItem("dashboard_creator_sessionId", sessionId);

    // Initialize state with semantics array to store dataset definitions
    let currentDashboardState = { widgets: [], sources: [], semantics: [] };
    let currentlyEditingWidgetId = null;
    let grid = null;
    //const PRODUCT_ID = 16;
    //const PRODUCT_ID = 189;
    const PRODUCT_ID = 213;

    // --- INITIALIZATION ---
    const initializeGrid = () => {
        const gridEl = dashboardContainer.querySelector('.grid-stack');
        if (gridEl) {
            grid = GridStack.init({
                float: true,
                cellHeight: '80px',
                minRow: 1,
                column: 12,
                margin: 10,
                disableResize: false,
                disableDrag: false,
                animate: true
            }, gridEl);

            grid.on('added', function (event, items) {
                items.forEach(function (item) {
                    const content = item.el.querySelector('.grid-stack-item-content');
                    if (content && window.initializeDynamicContent) {
                        window.initializeDynamicContent(content);
                    }
                });
            });

            grid.on('resizestop', function (event, el) {
                if (window.resizeActiveCharts) {
                    setTimeout(() => window.resizeActiveCharts(), 300);
                }
            });

            grid.on('change', function (event, items) {
                updateLocalStatePositions(items);
            });
        }
    };

    initializeGrid();

    // Helper: Sync GridStack positions back to local state object
    const updateLocalStatePositions = (items) => {
        if (!currentDashboardState || !currentDashboardState.widgets) return;

        items.forEach(item => {
            const widget = currentDashboardState.widgets.find(w => w.id === item.id);
            if (widget) {
                widget.grid = {
                    x: item.x,
                    y: item.y,
                    w: item.w,
                    h: item.h
                };
            }
        });
    };

    // --- SIGNALR ---
    const connection = new signalR.HubConnectionBuilder()
        .withUrl(`/hub/dashboardHub`)
        .withAutomaticReconnect()
        .configureLogging(signalR.LogLevel.Information)
        .build();

    async function startConnection() {
        try {
            await connection.start();
            console.log("SignalR Connected.");
        } catch (err) {
            setTimeout(startConnection, 5000);
        }
    }
    startConnection();

    connection.on("ReceiveFlowState", (payload) => {
        console.log("Layout Update:", payload);
        const step = payload.Step || payload.step;
        const status = payload.Status || payload.status;
        const data = payload.data || payload.Data || payload.Payload || payload.payload;

        updateFlowStateUI(step, status, data);
    });

    connection.on("LayoutPreview", (payload) => {
        console.log("skeleton Board:", payload);
        // Optional: Render skeleton here if desired
    });

    function updateFlowStateUI(stepName, status, data) {
        const container = document.getElementById('flow-state-container');
        let icon = '';
        let colorClass = 'text-zinc-600 dark:text-zinc-400';
        let containerClass = 'border-l-2 border-transparent pl-3 py-1';

        if (status === 'working') {
            icon = `<svg class="animate-spin h-4 w-4 mr-2 text-sky-600 flex-shrink-0" xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24"><circle class="opacity-25" cx="12" cy="12" r="10" stroke="currentColor" stroke-width="4"></circle><path class="opacity-75" fill="currentColor" d="M4 12a8 8 0 018-8V0C5.373 0 0 5.373 0 12h4zm2 5.291A7.962 7.962 0 014 12H0c0 3.042 1.135 5.824 3 7.938l3-2.647z"></path></svg>`;
            colorClass = 'text-sky-600';
            containerClass = 'border-l-2 border-sky-600/50 bg-sky-50/50 dark:bg-sky-900/10 pl-3 py-2 rounded-r-md';
        }
        else if (status === 'success') {
            icon = `<svg class="h-4 w-4 mr-2 text-emerald-500 flex-shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M5 13l4 4L19 7" /></svg>`;
            colorClass = 'text-emerald-600 dark:text-emerald-400';
            containerClass = 'border-l-2 border-emerald-500 pl-3 py-2';
        }
        else if (status === 'error') {
            icon = `<svg class="h-4 w-4 mr-2 text-red-500 flex-shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M12 9v2m0 4h.01m-6.938 4h13.856c1.54 0 2.502-1.667 1.732-3L13.732 4c-.77-1.333-2.694-1.333-3.464 0L3.34 16c-.77 1.333.192 3 1.732 3z" /></svg>`;
            colorClass = 'text-red-600 dark:text-red-400 font-medium';
        }
        else if (status === 'info') {
            icon = `<svg class="h-4 w-4 mr-2 text-indigo-500 flex-shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M13 16h-1v-4h-1m1-4h.01M21 12a9 9 0 11-18 0 9 9 0 0118 0z" /></svg>`;
            colorClass = 'text-indigo-600 dark:text-indigo-400';
        }

        let detailsHtml = '';
        if (Array.isArray(data) && data.length > 0 && typeof data[0] === 'string') {
            const listItems = data.map(step =>
                `<li class="flex items-start gap-2 mb-1 last:mb-0">
                <span class="mt-1.5 h-1 w-1 rounded-full bg-zinc-400 shrink-0"></span>
                <span>${step}</span>
             </li>`
            ).join('');

            detailsHtml = `
            <div class="mt-2 ml-6 p-3 bg-zinc-50 dark:bg-zinc-800/50 rounded-md text-xs text-zinc-600 dark:text-zinc-400 border border-zinc-200 dark:border-zinc-700">
                <div class="text-[10px] uppercase tracking-wider font-bold text-zinc-400 mb-1">AI Reasoning</div>
                <ul class="leading-relaxed">
                    ${listItems}
                </ul>
            </div>
        `;
        }

        const content = `
        <div class="flex flex-col animate-fade-in transition-all duration-300">
            <div class="flex items-center ${containerClass}">
                ${icon}
                <span class="${colorClass} text-sm font-medium">${stepName}</span>
            </div>
            ${detailsHtml}
        </div>
    `;
        container.innerHTML = content;
    }

    // --- WIDGET RENDERING ---
    const createWidgetElement = (widget) => {
        const gridStackItem = document.createElement('div');
        gridStackItem.className = 'grid-stack-item';
        gridStackItem.setAttribute('gs-id', widget.id);

        if (widget.grid) {
            if (widget.grid.x >= 0) gridStackItem.setAttribute('gs-x', widget.grid.x);
            if (widget.grid.y >= 0) gridStackItem.setAttribute('gs-y', widget.grid.y);
            if (widget.grid.w > 0) gridStackItem.setAttribute('gs-w', widget.grid.w);
            if (widget.grid.h > 0) gridStackItem.setAttribute('gs-h', widget.grid.h);
        }

        const contentWrapper = document.createElement('div');
        contentWrapper.className = 'grid-stack-item-content';

        const cardContent = document.createElement('div');
        cardContent.className = 'w-full h-full flex flex-col';

        const header = document.createElement('div');
        header.className = 'widget-header';
        header.innerHTML = `
            <h3 class="widget-title" title="${widget.name}">${widget.name}</h3>
            <button onclick="window.openConfigurationPanel('${widget.id}')" class="widget-menu-btn" title="Configure">
                <svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="currentColor" viewBox="0 0 16 16"><path d="M3 9.5a1.5 1.5 0 1 1 0-3 1.5 1.5 0 0 1 0 3m5 0a1.5 1.5 0 1 1 0-3 1.5 1.5 0 0 1 0 3m5 0a1.5 1.5 0 1 1 0-3 1.5 1.5 0 0 1 0 3"/></svg>
            </button>
        `;

        const contentBody = document.createElement('div');
        contentBody.className = 'widget-content-body relative';

        if (widget.option) {
            convertStringsToNumbers(widget.option);
        }

        let chunk = { type: 'chart', data: widget.option };
        if (widget.type.toLowerCase() === 'kpi') {
            chunk.type = 'kpi';
            let val = widget.option ? (widget.option.value || widget.option.Value) : 'N/A';
            chunk.data = { value: val, title: '' };
        } else if (widget.type.toLowerCase() === 'table') {
            chunk.type = 'table';
            chunk.data = widget.option;
        }

        if (window.renderChunk) {
            const renderedEl = window.renderChunk(chunk);
            if (renderedEl) contentBody.appendChild(renderedEl);
        } else {
            contentBody.innerHTML = '<div class="p-4 text-red-500">Error: renderChunk not loaded</div>';
        }

        cardContent.appendChild(header);
        cardContent.appendChild(contentBody);
        contentWrapper.appendChild(cardContent);
        gridStackItem.appendChild(contentWrapper);

        return gridStackItem;
    };

    const renderDashboardGrid = () => {
        if (!grid) return;
        grid.removeAll();

        if (!currentDashboardState || !currentDashboardState.widgets) return;

        grid.batchUpdate();
        currentDashboardState.widgets.forEach(widget => {
            const widgetElement = createWidgetElement(widget);
            grid.addWidget(widgetElement);
        });
        grid.commit();
    };

    // --- CONFIGURATION LOGIC ---

    // 1. LOOKUP HELPER
    // Finds the semantic definition (Dimension/Measure) for a specific ID
    // Uses the Global Semantics list found in BoardFull
    const findDefinition = (id, widgetSemanticId) => {
        // If we have specific datasets loaded
        if (currentDashboardState.semantics && currentDashboardState.semantics.length > 0) {
            // Filter to the specific dataset for this widget, or default to the first one
            const dataset = widgetSemanticId
                ? currentDashboardState.semantics.find(s => s.id === widgetSemanticId)
                : currentDashboardState.semantics[0];

            if (dataset) {
                const measure = (dataset.measures || []).find(m => m.id === id);
                if (measure) return { ...measure, flag: 'measure' };

                const dim = (dataset.dimensions || []).find(d => d.id === id);
                if (dim) return { ...dim, flag: 'dimension' };

                const col = (dataset.columns || []).find(c => c.id === id);
                if (col) return { ...col, flag: 'dimension' };
            }
        }
        return { id: id, name: id, flag: 'unknown' }; // Fallback
    };

    const renderPill = (item, axis) => {
        const pill = document.createElement('div');
        pill.className = 'pill';
        pill.dataset.id = item.id;
        const icon = (item.flag && item.flag.toLowerCase() === 'measure') ? '#' : 'Ab';

        pill.innerHTML = `
            <span class="flex items-center overflow-hidden"><span class="pill-icon flex-shrink-0">${icon}</span><span class="truncate" title="${item.name}">${item.name}</span></span>
            <button class="remove-pill-btn flex-shrink-0" onclick="window.removePill('${item.id}', '${axis}')"><svg class="h-3 w-3" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="3" d="M6 18L18 6M6 6l12 12"></path></svg></button>
        `;
        return pill;
    };

    const populateDropdown = (selectElement, widget, existingIds) => {
        selectElement.innerHTML = '<option value="">+ Add field</option>';

        // --- KEY CHANGE: Use Global Semantics ---
        // Try to find the dataset matching the widget's semantic ID
        const datasetReference = currentDashboardState.semantics.find(s => s.id === widget.semantic)
            || currentDashboardState.semantics[0]; // Fallback to first if not set

        if (!datasetReference) return; // No metadata available

        const availableMeasures = (datasetReference.measures || []).filter(m => !existingIds.has(m.id));
        const availableDimensions = (datasetReference.dimensions || []).filter(d => !existingIds.has(d.id));

        if (availableMeasures.length > 0) {
            const group = document.createElement('optgroup'); group.label = 'Measures';
            availableMeasures.forEach(m => group.appendChild(new Option(`# ${m.name}`, m.id)));
            selectElement.appendChild(group);
        }
        if (availableDimensions.length > 0) {
            const group = document.createElement('optgroup'); group.label = 'Dimensions';
            availableDimensions.forEach(d => group.appendChild(new Option(`Ab ${d.name}`, d.id)));
            selectElement.appendChild(group);
        }
    };

    const updatePillsAndDropdowns = (widget) => {
        configPillsX.innerHTML = ''; configPillsY.innerHTML = '';

        // Handle null checks on metrics
        const metrics = widget.metrics || { x: [], y: [] };

        // Ensure xItems are full objects for display, even if backend sent strings (though BoardFull usually returns objects)
        // If they are just strings, hydrate them using findDefinition
        const hydrate = (list) => {
            if (!list) return [];
            return list.map(item => {
                if (typeof item === 'string') return findDefinition(item, widget.semantic);
                return item;
            });
        };

        const xItems = hydrate(metrics.x);
        const yItems = hydrate(metrics.y);

        xItems.forEach(item => configPillsX.appendChild(renderPill(item, 'x')));
        yItems.forEach(item => configPillsY.appendChild(renderPill(item, 'y')));

        const allActiveIds = new Set([...xItems.map(i => i.id), ...yItems.map(i => i.id)]);
        populateDropdown(configAddXDropdown, widget, allActiveIds);
        populateDropdown(configAddYDropdown, widget, allActiveIds);
    };

    window.openConfigurationPanel = (widgetId) => {
        currentlyEditingWidgetId = widgetId;
        const widget = currentDashboardState?.widgets.find(w => w.id === widgetId);
        if (!widget) return;

        configWidgetName.value = widget.name;
        configWidgetType.value = widget.type;
        updatePillsAndDropdowns(widget);
        configPanelContainer.classList.add('visible');
    };

    window.removePill = (id, axis) => {
        const widget = currentDashboardState?.widgets.find(w => w.id === currentlyEditingWidgetId);
        if (!widget || !widget.metrics) return;

        const list = axis === 'x' ? widget.metrics.x : widget.metrics.y;
        if (!list) return;

        // Handle both object list and string list cases
        const index = list.findIndex(item => (typeof item === 'string' ? item === id : item.id === id));
        if (index > -1) {
            list.splice(index, 1);
            updatePillsAndDropdowns(widget);
        }
    };

    const closeConfigurationPanel = () => {
        configPanelContainer.classList.remove('visible');
        currentlyEditingWidgetId = null;
    };

    const addFieldFromDropdown = (axis) => {
        const widget = currentDashboardState?.widgets.find(w => w.id === currentlyEditingWidgetId);
        if (!widget) return;

        const dropdown = axis === 'x' ? configAddXDropdown : configAddYDropdown;
        const selectedId = dropdown.value;
        if (!selectedId) return;

        // Use findDefinition to get the full object for local state display
        const fieldToAdd = findDefinition(selectedId, widget.semantic);

        if (fieldToAdd) {
            if (!widget.metrics) widget.metrics = { x: [], y: [], single: [] };
            if (!widget.metrics[axis]) widget.metrics[axis] = [];

            widget.metrics[axis].push(fieldToAdd);
            updatePillsAndDropdowns(widget);
        }
        dropdown.value = '';
    };

    // --- ACTIONS: GENERATE, UPDATE, SAVE, ADD ---

    // 1. GENERATE
    const generateDashboard = async () => {
        const flowContainer = document.getElementById('flow-state-container');
        flowContainer.innerHTML = '<span class="text-zinc-400 italic">Initializing...</span>';
        const userPrompt = promptInput.value.trim();
        if (!userPrompt) return;

        if (grid) grid.removeAll();
        currentDashboardState = { widgets: [], sources: [], semantics: [] };

        generateBtn.disabled = true;
        generateBtn.textContent = 'Thinking...';

        //const sources = [{ from: "query", entity: "33" }];
          const sources = [{ from: "product", entity: "213" }];
        //const sources = [
        //    {
        //        "from": "product",
        //        "entity": "189"
        //    },
        //    {
        //        "from": "query",
        //        "entity": "34"
        //    }
        //]
        const boardRequest = { sessionId, userPrompt, sources };
        //const boardRequest = {'vp_d222ce45-164a-4584-afaa-e50707a56d22', userPrompt, sources };
        

        try {
            const boardFullResponse = await connection.invoke("CreateDashboard", boardRequest);
            console.log("Dashboard generated:", boardFullResponse);
            if (boardFullResponse) {
                // IMPORTANT: Store the full board, including Semantics
                currentDashboardState = boardFullResponse;
                renderDashboardGrid();
            } else {
                updateFlowStateUI("No dashboard returned", "error");
            }
        } catch (err) {
            console.error(err);
            updateFlowStateUI("Generation Failed", "error");
        } finally {
            generateBtn.disabled = false;
            generateBtn.textContent = 'Generate Dashboard';
        }
    };

    // 2. APPLY CHANGES (UPDATE WIDGET)
    const applyWidgetChanges = async () => {
        if (!currentlyEditingWidgetId) return;
        const widget = currentDashboardState.widgets.find(w => w.id === currentlyEditingWidgetId);
        if (!widget) return;

        const newName = configWidgetName.value;
        const newType = configWidgetType.value;

        // Get updated metrics from local state
        const currentMetrics = widget.metrics || { x: [], y: [] };

        applyChangesBtn.disabled = true;
        applyChangesBtn.textContent = 'Regenerating...';

        // HELPER: Map UI Objects {id, name} -> DTO Strings ["id"]
        // The backend expects List<string> for metrics
        const mapToDtoList = (list) => {
            if (!list) return [];
            return list.map(item => {
                return (typeof item === 'object' && item !== null) ? (item.id || item.name) : item;
            });
        };

        const updateRequest = {
            id: currentlyEditingWidgetId,
            name: newName,
            type: newType,
            note: widget.note || null,
            query: "",

            // GridGenDto
            grid: {
                x: parseInt(widget.grid?.x || 0),
                y: parseInt(widget.grid?.y || 0),
                w: parseInt(widget.grid?.w || 6),
                h: parseInt(widget.grid?.h || 5)
            },

            // MetricsGenDto: Ensure these are lists of strings
            metrics: {
                x: mapToDtoList(currentMetrics.x),
                y: mapToDtoList(currentMetrics.y),
                single: mapToDtoList(currentMetrics.single)
            },

            series: [],
            option: null
        };

        try {
            // Backend returns a fully formed WidgetCommon
            const updatedWidget = await connection.invoke("RegenerateWidget", updateRequest, sessionId);

            if (updatedWidget) {
                // Update Local State
                const widgetIndex = currentDashboardState.widgets.findIndex(w => w.id === currentlyEditingWidgetId);
                if (widgetIndex !== -1) currentDashboardState.widgets[widgetIndex] = updatedWidget;

                // Update GridStack
                const oldEl = document.querySelector(`.grid-stack-item[gs-id='${currentlyEditingWidgetId}']`);
                if (oldEl && grid) {
                    grid.removeWidget(oldEl, false);
                    const newContent = createWidgetElement(updatedWidget);
                    grid.addWidget(newContent);
                }
                closeConfigurationPanel();
            }
        } catch (err) {
            console.error(err);
            alert("Regeneration failed: " + err.toString());
        } finally {
            applyChangesBtn.disabled = false;
            applyChangesBtn.textContent = 'Apply Changes';
        }
    };

    // 3. SAVE BOARD
    const saveDashboard = async () => {
        if (!currentDashboardState || !currentDashboardState.widgets || currentDashboardState.widgets.length === 0) {
            alert("Nothing to save.");
            return;
        }

        saveBoardBtn.disabled = true;
        saveBoardBtn.innerHTML = 'Saving...';

        try {
            const payload = {
                ...currentDashboardState,
                sources: currentDashboardState.sources || [{ from: "Product", entity: PRODUCT_ID.toString() }]
            };

            const response = await fetch('/bi', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(payload)
            });

            if (response.ok) {
                const result = await response.json();
                if (result.data && result.data.id) {
                    currentDashboardState.id = result.data.id;
                }
                saveBoardBtn.innerHTML = 'Saved ✓';
                setTimeout(() => {
                    saveBoardBtn.innerHTML = `
                        <svg class="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M8 7H5a2 2 0 00-2 2v9a2 2 0 002 2h14a2 2 0 002-2V9a2 2 0 00-2-2h-3m-1 4l-3 3m0 0l-3-3m3 3V4"></path></svg>
                        Save Board
                     `;
                    saveBoardBtn.disabled = false;
                }, 2000);
            } else {
                throw new Error("API responded with " + response.status);
            }
        } catch (err) {
            console.error(err);
            alert("Save failed: " + err.message);
            saveBoardBtn.disabled = false;
            saveBoardBtn.textContent = 'Save Board';
        }
    };

    // 4. ADD WIDGET (Create New)
    const addNewWidget = async () => {
        addWidgetBtn.disabled = true;
        addWidgetBtn.textContent = 'Creating...';

        // Default to the first available dataset reference ID for the new widget
        // If no semantics are loaded yet, this will be null, and the backend needs to handle or return error
        // But usually, semantics are loaded via GetSourceDefinitions or CreateDashboard before adding widgets.
        // However, if the user manually adds a widget, we just send empty metrics.

        const newWidgetRequest = {
            name: "New Widget",
            type: "bar",
            query: "",
            grid: {
                x: 0,
                y: 0,
                w: 6,
                h: 5
            },
            // Empty lists for new widget
            metrics: {
                x: [],
                y: [],
                single: []
            },
            series: []
        };

        try {
            // Hub Signature: CreateWidget(WidgetGenDto request, string sessionId)
            const createdWidget = await connection.invoke("CreateWidget", newWidgetRequest, sessionId);

            if (createdWidget) {
                if (!currentDashboardState) {
                    currentDashboardState = {
                        widgets: [],
                        sources: [{ from: "product", entity: PRODUCT_ID }],
                        semantics: []
                    };
                }

                currentDashboardState.widgets.push(createdWidget);
                const widgetEl = createWidgetElement(createdWidget);
                grid.addWidget(widgetEl);

                // Open config immediately
                window.openConfigurationPanel(createdWidget.id);
            }
        } catch (err) {
            console.error(err);
            alert("Failed to create widget.");
        } finally {
            addWidgetBtn.disabled = false;
            addWidgetBtn.innerHTML = `
                <svg class="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M12 4v16m8-8H4"></path></svg>
                Add Widget
            `;
        }
    };

    // EVENT LISTENERS
    generateBtn.addEventListener("click", generateDashboard);
    saveBoardBtn.addEventListener("click", saveDashboard);
    addWidgetBtn.addEventListener("click", addNewWidget);

    closePanelBtn.addEventListener('click', closeConfigurationPanel);
    applyChangesBtn.addEventListener('click', applyWidgetChanges);
    configAddXDropdown.addEventListener('change', () => addFieldFromDropdown('x'));
    configAddYDropdown.addEventListener('change', () => addFieldFromDropdown('y'));
    configPanelContainer.addEventListener('click', (e) => { if (e.target === configPanelContainer) closeConfigurationPanel(); });
});
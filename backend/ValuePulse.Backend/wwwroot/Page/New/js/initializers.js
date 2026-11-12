'use strict';

const activeCharts = new Map();
const dataTableInstances = new Map();
 

const functionRegistry = {
     
    bubbleSize: (data) => {
        // data[2] is usually the magnitude in bubble charts
        const val = data[2];
        return Math.sqrt(val) * 1.5;
    },
    // Keep fallback just in case
    bubbleSizeSqrt: (data) => Math.sqrt(data[2]) * 1.5
};

const jsonReviver = (key, value) => {
    if (value && typeof value === 'object' && value.__functionName) {
        return functionRegistry[value.__functionName] || null;
    }
    return value;
};

// --- Core Initialization Logic ---

const initializeDynamicContent = (container) => {
    // Highlight Code
    container.querySelectorAll('pre code.language-sql').forEach(block => Prism.highlightElement(block));

    // Init ECharts
    container.querySelectorAll('.echart-init').forEach(el => initializeChart(el));

    // Init Tables
    container.querySelectorAll('.datatable-wrapper-custom').forEach(wrapper => initializeDataTable(wrapper));
};

const initializeChart = (chartContainer) => {
    const chartId = chartContainer.id;

    if (!chartId || activeCharts.has(chartId) || !chartContainer.dataset.chartOption) return;

    try {
        const chartData = JSON.parse(chartContainer.dataset.chartOption, jsonReviver);
        const isDark = document.documentElement.classList.contains('dark');

        // FIX: Use requestAnimationFrame to ensure container has layout dimensions before init
        requestAnimationFrame(() => {
            const chartInstance = echarts.init(chartContainer, isDark ? 'dark' : null);
            chartInstance.setOption(chartData);
            activeCharts.set(chartId, chartInstance);

            // Auto-resize observer for responsive layouts
            new ResizeObserver(() => {
                chartInstance.resize();
            }).observe(chartContainer);
        });

    } catch (e) {
        console.error("Error initializing chart:", e);
    }
};

const initializeDataTable = (wrapper) => {
    try {
        const table = wrapper.querySelector('.datatable-init');
        const tableId = wrapper.dataset.tableId;

        if (table && tableId && !dataTableInstances.has(tableId)) {
            const dataTable = new simpleDatatables.DataTable(table, {
                perPage: 5,
                perPageSelect: false,
                searchable: true,
                sortable: true,
                fixedHeight: true, // Better for widgets
            });

            dataTableInstances.set(tableId, dataTable);

            // Hook custom pagination controls
            dataTable.on("datatable.init", function () {
                const parent = wrapper;
                // Bind your custom controls here if using external buttons
            });
        }
    } catch (e) {
        console.error("Error initializing datatables:", e);
    }
};

// --- NEW: Resize Handler for GridStack ---
const resizeActiveCharts = () => {
    activeCharts.forEach(chart => chart.resize());
};

// Export to global scope for creator.js
window.initializeDynamicContent = initializeDynamicContent;
window.initializeChart = initializeChart;
window.resizeActiveCharts = resizeActiveCharts;
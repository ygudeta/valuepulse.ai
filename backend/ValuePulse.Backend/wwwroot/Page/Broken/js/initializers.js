'use strict';

const activeCharts = new Map();
const dataTableInstances = new Map();

const functionRegistry = {
    /**
     * Calculates bubble size for an ECharts scatter plot.
     * Expects data format [x, y, size, ...].
     * @param {Array} data The data item array from ECharts.
     * @returns {number} The calculated symbol size.
     */
    bubbleSizeSqrt: (data) => {
        // data[2] corresponds to the 'size' value from the backend query.
        return Math.sqrt(data[2]) * 1.5;
    }
    // You can add other dynamic functions here in the future if needed.
};

/**
 * A reviver function for JSON.parse. It looks for objects with a `__functionName`
 * property and replaces them with the actual function from our secure registry.
 */
const jsonReviver = (key, value) => {
    if (value && typeof value === 'object' && value.__functionName) {
        const funcName = value.__functionName;
        if (typeof functionRegistry[funcName] === 'function') {
            return functionRegistry[funcName]; // Return the actual function
        } else {
            console.error(`Function '${funcName}' not found in the registry.`);
            return null; // Return null if the function name is invalid
        }
    }
    return value;
};


const initializeDynamicContent = (container) => {
    container.querySelectorAll('pre code.language-sql').forEach(block => Prism.highlightElement(block));
    container.querySelectorAll('.echart-init').forEach(el => initializeChart(el));
    container.querySelectorAll('.datatable-wrapper-custom').forEach(wrapper => initializeDataTable(wrapper));
};

const initializeChart = (chartContainer) => {
    const chartId = chartContainer.id;
    if (!chartId || activeCharts.has(chartId) || !chartContainer.dataset.chartOption) return;
    try {
        const chartData = JSON.parse(chartContainer.dataset.chartOption, jsonReviver);
        const chartInstance = echarts.init(chartContainer, document.documentElement.classList.contains('dark') ? 'dark' : null);
        chartInstance.setOption(chartData);
        activeCharts.set(chartId, chartInstance);
    } catch (e) { console.error("Error initializing chart:", e); }
};
// <<< FIX: Expose initializeChart on the window object >>>
// This allows the click handler inside createDataVisualizationElement to call it.
window.initializeChart = initializeChart;

const initializeDataTable = (wrapper) => {
    try {
        const table = wrapper.querySelector('.datatable-init');
        const tableId = wrapper.dataset.tableId;

        if (table && tableId && !dataTableInstances.has(tableId)) {
            const dataTable = new simpleDatatables.DataTable(table, {
                perPage: 5,
                perPageSelect: false,
                searchable: true,
                sortable: true
            });

            dataTableInstances.set(tableId, dataTable);

            dataTable.on("datatable.init", function () {
                const perPage = this.options?.perPage || 5;

                const pageSizeSelect = document.querySelector(`#dt-controls-${tableId} .dt-page-size`);
                if (pageSizeSelect) {
                    pageSizeSelect.value = perPage;
                    pageSizeSelect.addEventListener("change", e => {
                        dataTable.update({ perPage: parseInt(e.target.value, 10) });
                    });
                }

                const prevBtn = document.querySelector(`#dt-controls-${tableId} .dt-prev-page`);
                const nextBtn = document.querySelector(`#dt-controls-${tableId} .dt-next-page`);
                if (prevBtn) prevBtn.addEventListener("click", () => dataTable.prev());
                if (nextBtn) nextBtn.addEventListener("click", () => dataTable.next());

                updateCustomPagingControls(tableId);
            });

            dataTable.on("datatable.update", () => updateCustomPagingControls(tableId));
            dataTable.on("datatable.search", () => updateCustomPagingControls(tableId));
            dataTable.on("datatable.page", () => updateCustomPagingControls(tableId));
        }
    } catch (e) {
        console.error("Error initializing datatables:", e);
    }
};


const updateCustomPagingControls = (tableId) => {
    const instance = dataTableInstances.get(tableId);
    const wrapper = document.querySelector(`[data-table-id="${tableId}"]`);
    if (!instance || !wrapper) return;
    const pageInfo = wrapper.querySelector('.dt-page-info');
    const prevBtn = wrapper.querySelector('.dt-prev-page');
    const nextBtn = wrapper.querySelector('.dt-next-page');

    if (!instance.pages || instance.pages.length === 0) {
        pageInfo.textContent = "No entries found";
        prevBtn.disabled = true;
        nextBtn.disabled = true;
    } else {
        pageInfo.textContent = `Page ${instance.currentPage + 1} of ${instance.totalPages}`;
        prevBtn.disabled = instance.currentPage <= 0;
        nextBtn.disabled = instance.currentPage >= instance.totalPages - 1;
    }
};
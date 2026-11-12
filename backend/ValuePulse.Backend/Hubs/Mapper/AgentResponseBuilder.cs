using System.Collections.Generic;
using System.Linq;
using Valuepulse.Backend.Agents.Tools;

namespace ValuePulse.Backend.API.Hubs.Mapper
{
    public interface IAgentResponseBuilder
    {
        IAgentResponseBuilder WithHtml(string html, string title = null);
        IAgentResponseBuilder WithMarkdown(string markdown, string title = null);
        IAgentResponseBuilder WithIntroduction(string title, string sub = null, string symbol = null, string color = null);
        IAgentResponseBuilder AddCards<T>(IEnumerable<T> items, Func<T, FormatCardsDto.CardItem> cardFactory, string title = null);
        IAgentResponseBuilder AddList<T>(IEnumerable<T> items, Func<T, string> htmlFactory, string style = "disc", string title = null);
        IAgentResponseBuilder WithSuggestions(IEnumerable<SuggestedAction> suggestions, string title = "Suggested Next Steps");
        IAgentResponseBuilder AddChart(object echartsOption, string title = null);
        IAgentResponseBuilder AddTable(List<string> columns, List<List<object>> rows, string title = null, string executedSql = null);
        IAgentResponseBuilder AddTabs(List<FormatCompoundBaseDto> tabContent, List<string> tabNames, string title = null);

        // --- NEW METHODS TO ADD ---
        IAgentResponseBuilder AddButtons(IEnumerable<FormatButtonsDto.ButtonItem> buttons, string title = null, string justify = "left");
        IAgentResponseBuilder AddDisks(IEnumerable<FormatDisksDto.DiskDto> disks, string title = null);
        IAgentResponseBuilder AddRecords(IEnumerable<FormatRecordsDto.RecordDto> records, string title = null);
        IAgentResponseBuilder AddRecords(IEnumerable<FormatRecordsDto.RecordDto> records, string title, bool? extended);
        IAgentResponseBuilder AddSourcesList(IEnumerable<FormatListDto.ListItem> items, string title = "Sources");
        IAgentResponseBuilder AddLineage(object lineageData, string title = null);

        IAgentResponseBuilder AddChunks(IEnumerable<FormatCompoundBaseDto> chunks);
        List<FormatCompoundBaseDto> Build();
    }

    public class AgentResponseBuilder : IAgentResponseBuilder
    {
        private readonly List<FormatCompoundBaseDto> _chunks = new();

        
        public IAgentResponseBuilder WithHtml(string html, string title = null)
        {
            _chunks.Add(new FormatHtmlDto { Title = title, Data = html ?? string.Empty });
            return this;
        }

        public IAgentResponseBuilder WithMarkdown(string markdown, string title = null)
        {
            _chunks.Add(new FormatMarkdownDto { Title = title, Data = markdown ?? string.Empty });
            return this;
        }

        public IAgentResponseBuilder WithIntroduction(string title, string sub = null, string symbol = null, string color = null)
        {
            _chunks.Add(new FormatIntroductionDto
            {
                Title = title ?? string.Empty,
                Sub = sub,
                Symbol = symbol,
                Color = color
            });
            return this;
        }

        public IAgentResponseBuilder AddCards<T>(IEnumerable<T> items, Func<T, FormatCardsDto.CardItem> cardFactory, string title = null)
        {
            if (items == null || !items.Any()) return this;
            _chunks.Add(new FormatCardsDto { Title = title, Data = items.Select(cardFactory).ToList() });
            return this;
        }

        public IAgentResponseBuilder AddList<T>(IEnumerable<T> items, Func<T, string> htmlFactory, string style = "disc", string title = null)
        {
            if (items == null || !items.Any()) return this;
            _chunks.Add(new FormatListDto { Title = title, Style = style, Data = items.Select(i => new FormatListDto.ListItem { Html = htmlFactory(i) }).ToList() });
            return this;
        }

        public IAgentResponseBuilder WithSuggestions(IEnumerable<SuggestedAction> suggestions, string title = "Follow-ups")
        {
            var validSuggestions = suggestions?.Where(s => s != null && !string.IsNullOrWhiteSpace(s.DisplayText)).ToList();
            if (validSuggestions == null || !validSuggestions.Any()) return this;

            var listItems = validSuggestions.Select(s => new FormatListDto.ListItem
            {
                Html = s.DisplayText,
                Action = new ResponseActionDto { Type = "followup", Prompt = s.Payload, Reference = s.Payload }
            }).ToList();

            _chunks.Add(new FormatListDto { Title = title, Data = listItems, Style = null });
            return this;
        }

        /// <summary>
        /// --- NEW OVERLOAD ---
        /// Handles the modern, component-based suggestion format. It takes a list of
        /// pre-formatted DTOs (like cards, buttons, etc.) and adds them directly to the response.
        /// </summary>
        public IAgentResponseBuilder WithSuggestions(IEnumerable<FormatCompoundBaseDto> suggestionComponents)
        {
            // The logic is to simply add the collection of already-built components to the main response.
            if (suggestionComponents != null && suggestionComponents.Any())
            {
                AddChunks(suggestionComponents);
            }
            return this;
        }

        public IAgentResponseBuilder AddChart(object echartsOption, string title = null)
        {
            _chunks.Add(new FormatChartDto { Title = title, Data = new FormatChartDto.ChartDataDto { Option = echartsOption ?? new object() } });
            return this;
        }

        public IAgentResponseBuilder AddTabs(List<FormatCompoundBaseDto> tabContent, List<string> tabNames, string title = null)
        {
            if (tabContent == null || !tabContent.Any()) return this;
            _chunks.Add(new FormatTabsDto { Title = title, Data = tabContent, Names = tabNames });
            return this;
        }

        public IAgentResponseBuilder AddTable(List<string> columns, List<List<object>> rows, string title = null, string executedSql = null)
        {
            _chunks.Add(new FormatTableDto
            {
                Title = title,
                Data = new FormatTableDto.ViewTableDto
                {
                    Columns = columns ?? new List<string>(),
                    Rows = (rows ?? new List<List<object>>()).Select(row => (row ?? new List<object>()).Select(cell => cell?.ToString() ?? string.Empty).ToList()).ToList(),
                    //ExecutedSql = SqlFormatterHelper.Format(executedSql) ?? string.Empty
                }
            });
            return this;
        }

        
        /// <summary>
        /// Adds a component with a list of simple buttons, often used for prompts.
        /// </summary>
        public IAgentResponseBuilder AddButtons(IEnumerable<FormatButtonsDto.ButtonItem> buttons, string title = null, string justify = "left")
        {
            if (buttons == null || !buttons.Any()) return this;
            _chunks.Add(new FormatButtonsDto { Title = title, Data = buttons.ToList(), Justify = justify });
            return this;
        }

        /// <summary>
        /// Adds a disk usage visualization component.
        /// </summary>
        public IAgentResponseBuilder AddDisks(IEnumerable<FormatDisksDto.DiskDto> disks, string title = null)
        {
            if (disks == null || !disks.Any()) return this;
            _chunks.Add(new FormatDisksDto { Title = title, Data = disks.ToList() });
            return this;
        }

        /// <summary>
        /// Adds a list of records, like products or assets.
        /// </summary>
        public IAgentResponseBuilder AddRecords(IEnumerable<FormatRecordsDto.RecordDto> records, string title = null)
        {
            return AddRecords(records, title, null);
        }

        public IAgentResponseBuilder AddRecords(IEnumerable<FormatRecordsDto.RecordDto> records, string title, bool? extended)
        {
            if (records == null || !records.Any()) return this;
            _chunks.Add(new FormatRecordsDto { Title = title, Data = records.ToList(), Extended = extended });
            return this;
        }

        public IAgentResponseBuilder AddSourcesList(IEnumerable<FormatListDto.ListItem> items, string title = "Sources")
        {
            if (items == null || !items.Any()) return this;
            _chunks.Add(new FormatListDto
            {
                Title = title,
                Symbol = "vp:i-[mdi--world-wide-web]",
                Color = "oklch(0.7 0.165 254.624)",
                Style = "decimal",
                Gap = "small",
                Data = items.ToList()
            });
            return this;
        }

        /// <summary>
        /// Adds a data lineage visualization component.
        /// </summary>
        public IAgentResponseBuilder AddLineage(object lineageData, string title = null)
        {
            if (lineageData == null) return this;
            _chunks.Add(new FormatLineageDto { Title = title, Data = lineageData });
            return this;
        }

        public IAgentResponseBuilder AddChunks(IEnumerable<FormatCompoundBaseDto> chunks)
        {
            if (chunks != null) _chunks.AddRange(chunks.Where(c => c != null));
            return this;
        }

        public List<FormatCompoundBaseDto> Build()
        {
            return _chunks;
        }
    }
}
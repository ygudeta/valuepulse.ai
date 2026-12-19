using Valuepulse.Backend.Agents.Pipeline;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests
{
    /// <summary>A11: what a thread chose and edited is kept on the server, per person, and follows the thread.</summary>
    public class AnswerThreadMemoryTests
    {
        [Fact]
        public void A_choice_and_an_edit_are_found_again_by_a_new_reader_of_the_same_thread()
        {
            var memory = new AnswerThreadMemory();
            memory.Choose(1, 7, "thread-a", "session-1", "rank:publisher_name", "count_rows");
            memory.Edit(1, 7, "thread-a", "session-1", AnswerThreadMemory.EditKey("filter", "s.height_cm", "Filter"), new ThreadChipEdit("s.height_cm > 150", ">", "190"));

            // a reload: a different chat session, the same saved thread
            Assert.Equal("count_rows", memory.Choices(1, 7, "thread-a", "session-2")["rank:publisher_name"]);
            Assert.Equal("190", memory.Edits(1, 7, "thread-a", "session-2")["filter|s.height_cm"].Value);
        }

        [Fact]
        public void What_was_chosen_before_the_thread_had_an_id_moves_to_the_thread()
        {
            var memory = new AnswerThreadMemory();
            memory.Choose(1, 7, null, "session-1", "rank:x", "count_rows");
            // the first answer is saved as a thread; the next answer carries both ids
            Assert.Equal("count_rows", memory.Choices(1, 7, "thread-a", "session-1")["rank:x"]);
            Assert.Equal("count_rows", memory.Choices(1, 7, "thread-a", null)["rank:x"]);
        }

        [Fact]
        public void Another_thread_another_person_and_another_company_see_nothing()
        {
            var memory = new AnswerThreadMemory();
            memory.Choose(1, 7, "thread-a", null, "rank:x", "count_rows");
            Assert.Empty(memory.Choices(1, 7, "thread-b", null));
            Assert.Empty(memory.Choices(1, 8, "thread-a", null));
            Assert.Empty(memory.Choices(2, 7, "thread-a", null));
            Assert.Empty(memory.Choices(1, 7, null, null));
        }

        [Fact]
        public void A_later_edit_overwrites_and_an_old_thread_is_forgotten()
        {
            var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
            var memory = new AnswerThreadMemory(() => now);
            var key = AnswerThreadMemory.EditKey("period", "d", "Period");
            memory.Edit(1, 7, "t", null, key, new ThreadChipEdit("d > 1", ">", "2"));
            memory.Edit(1, 7, "t", null, key, new ThreadChipEdit("d > 1", ">", "3"));
            Assert.Equal("3", memory.Edits(1, 7, "t", null)[key].Value);
            now = now.Add(AnswerThreadMemory.Lifetime).AddMinutes(1);
            Assert.Empty(memory.Edits(1, 7, "t", null));
        }

        [Fact]
        public void An_edit_key_ignores_how_the_column_is_quoted()
        {
            Assert.Equal(AnswerThreadMemory.EditKey("filter", "`s`.`height_cm`", "x"), AnswerThreadMemory.EditKey("filter", "s.height_cm", "x"));
        }
    }
}

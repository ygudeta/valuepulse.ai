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

        private sealed class FakeStore : IAnswerThreadMemoryStore
        {
            public readonly Dictionary<string, ThreadMemoryRecord> Rows = new();
            private static string K(long c, long u, string k) => $"{c}/{u}/{k}";
            public Task<ThreadMemoryRecord?> LoadAsync(long c, long u, string k, CancellationToken ct) => Task.FromResult(Rows.TryGetValue(K(c, u, k), out var r) ? r : null);
            public Task SaveAsync(long c, long u, string k, ThreadMemoryRecord r, CancellationToken ct) { Rows[K(c, u, k)] = r; return Task.CompletedTask; }
            public Task DeleteAsync(long c, long u, string k, CancellationToken ct) { Rows.Remove(K(c, u, k)); return Task.CompletedTask; }
        }

        [Fact]
        public async Task A_choice_and_an_edit_survive_a_restart_and_reach_another_instance()
        {
            var store = new FakeStore();
            var first = new AnswerThreadMemory();
            await first.LoadAsync(store, 1, 7, "t1", "s1");
            first.Choose(1, 7, "t1", "s1", "rank:x", "count_rows");
            first.Edit(1, 7, "t1", "s1", "filter|h", new ThreadChipEdit("h > 1", ">", "2"));
            await first.SaveAsync(store, 1, 7, "t1", "s1");

            // a new process (restart) or a second API instance: empty cache, same database
            var second = new AnswerThreadMemory();
            Assert.Empty(second.Choices(1, 7, "t1", "s1"));
            await second.LoadAsync(store, 1, 7, "t1", "s1");
            Assert.Equal("count_rows", second.Choices(1, 7, "t1", "s1")["rank:x"]);
            Assert.Equal("2", second.Edits(1, 7, "t1", "s1")["filter|h"].Value);

            // someone else's thread reads nothing
            await second.LoadAsync(store, 1, 8, "t1", "s1");
            Assert.Empty(second.Choices(1, 8, "t1", "s1"));
        }

        [Fact]
        public async Task Memory_saved_under_the_session_moves_to_the_thread_and_old_memory_is_dropped()
        {
            var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
            var store = new FakeStore();
            var a = new AnswerThreadMemory(() => now);
            await a.LoadAsync(store, 1, 7, null, "s1");
            a.Choose(1, 7, null, "s1", "rank:x", "count_rows");
            await a.SaveAsync(store, 1, 7, null, "s1");
            Assert.True(store.Rows.ContainsKey("1/7/s:s1"));

            var b = new AnswerThreadMemory(() => now);
            await b.LoadAsync(store, 1, 7, "t1", "s1");
            Assert.Equal("count_rows", b.Choices(1, 7, "t1", "s1")["rank:x"]);
            Assert.True(store.Rows.ContainsKey("1/7/t:t1"));
            Assert.False(store.Rows.ContainsKey("1/7/s:s1"));

            now = now.Add(AnswerThreadMemory.Lifetime).AddMinutes(1);
            var c = new AnswerThreadMemory(() => now);
            await c.LoadAsync(store, 1, 7, "t1", null);
            Assert.Empty(c.Choices(1, 7, "t1", null));
        }

        [Fact]
        public void An_edit_key_ignores_how_the_column_is_quoted()
        {
            Assert.Equal(AnswerThreadMemory.EditKey("filter", "`s`.`height_cm`", "x"), AnswerThreadMemory.EditKey("filter", "s.height_cm", "x"));
        }
    }
}

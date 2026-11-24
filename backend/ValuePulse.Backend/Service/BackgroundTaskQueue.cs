using System.Threading.Channels;

namespace ValuePulse.Backend.API.Service
{
    public class BackgroundTaskQueue : IBackgroundTaskQueue
    {
        private readonly Channel<Func<IServiceProvider, CancellationToken, Task>> _queue;

        public BackgroundTaskQueue(IConfiguration configuration)
        {
            // Use a Bounded channel to prevent the queue from growing indefinitely
            // and consuming all memory if the worker can't keep up.
            int capacity = configuration.GetValue<int>("QueueCapacity", 100);

            var options = new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.Wait // Wait for space to be available
            };
            _queue = Channel.CreateBounded<Func<IServiceProvider, CancellationToken, Task>>(options);
        }

        public void QueueBackgroundWorkItem(Func<IServiceProvider, CancellationToken, Task> workItem)
        {
            if (workItem == null)
            {
                throw new ArgumentNullException(nameof(workItem));
            }

            // This will block if the queue is full, which is the desired behavior
            // to prevent overwhelming the system.
            if (!_queue.Writer.TryWrite(workItem))
            {
                // This case should ideally not be hit with FullMode.Wait, but is here for safety.
                throw new InvalidOperationException("Failed to write to the background queue.");
            }
        }

        public async Task<Func<IServiceProvider, CancellationToken, Task>> DequeueAsync(CancellationToken cancellationToken)
        {
            // Asynchronously waits until an item is available to be read.
            var workItem = await _queue.Reader.ReadAsync(cancellationToken);
            return workItem;
        }
    }
}

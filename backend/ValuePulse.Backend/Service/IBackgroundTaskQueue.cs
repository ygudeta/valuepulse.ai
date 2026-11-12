namespace ValuePulse.Backend.API.Service
{
    public interface IBackgroundTaskQueue
    {
        /// <summary>
        /// Adds a work item to the queue. The work item is a function that accepts
        /// a service provider (for DI) and a cancellation token.
        /// </summary>
        void QueueBackgroundWorkItem(Func<IServiceProvider, CancellationToken, Task> workItem);

        /// <summary>
        /// Dequeues a work item from the queue, waiting if no item is available.
        /// </summary>
        Task<Func<IServiceProvider, CancellationToken, Task>> DequeueAsync(CancellationToken cancellationToken);
    }
}

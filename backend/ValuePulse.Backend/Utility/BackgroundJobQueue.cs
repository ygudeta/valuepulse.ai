using System.Threading.Channels;
using ValuePulse.Backend.API.ControllerModels; 

namespace ValuePulse.Backend.API.Utility
{
    public class BackgroundJobQueue : IBackgroundJobQueue
    {
        private readonly Channel<Func<CancellationToken, Task>> _queue = Channel.CreateUnbounded<Func<CancellationToken, Task>>();

        public void Enqueue(Func<CancellationToken, Task> job)
        {
            if (job == null) throw new ArgumentNullException(nameof(job));
            _queue.Writer.TryWrite(job);
        }

        public async Task<Func<CancellationToken, Task>> DequeueAsync(CancellationToken cancellationToken)
        {
            return await _queue.Reader.ReadAsync(cancellationToken);
        }
    }

}

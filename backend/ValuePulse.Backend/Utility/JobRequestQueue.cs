using System.Threading.Channels;

namespace ValuePulse.Backend.API.Utility
{
    public interface IJobRequestQueue<T>
    {
        void Enqueue(T jobRequest);
        Task<T> DequeueAsync(CancellationToken cancellationToken);
    }

    public class JobRequestQueue<T> : IJobRequestQueue<T>
    {
        private readonly Channel<T> _channel = Channel.CreateUnbounded<T>();

        public void Enqueue(T jobRequest)
        {
            _channel.Writer.TryWrite(jobRequest);
        }

        public async Task<T> DequeueAsync(CancellationToken cancellationToken)
        {
            return await _channel.Reader.ReadAsync(cancellationToken);
        }
    }
}

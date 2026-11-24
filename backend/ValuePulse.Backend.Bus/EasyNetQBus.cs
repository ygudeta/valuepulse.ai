using EasyNetQ;
using System;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Bus
{
    /// <summary>
    /// A simple wrapper around EasyNetQ's IBus for publishing and subscribing to messages.
    /// </summary>
    public class EasyNetQBus : IDisposable
    {
        private readonly IBus _bus;
        private bool disposed = false;

        /// <summary>
        /// Initializes a new instance of the EasyNetQBus class.
        /// </summary>
        /// <param name="rabbitMqConnectionString">The connection string for RabbitMQ.</param>
        public EasyNetQBus(string rabbitMqConnectionString)
        {
            if (string.IsNullOrEmpty(rabbitMqConnectionString))
            {
                throw new ArgumentNullException(nameof(rabbitMqConnectionString), "RabbitMQ connection string cannot be null or empty.");
            }

            // Create the EasyNetQ bus instance
            // Consider adding robust error handling and logging here in a real application
            _bus = RabbitHutch.CreateBus(rabbitMqConnectionString);
            Console.WriteLine("EasyNetQ bus created successfully.");
        }

        /// <summary>
        /// Publishes a message to the message bus.
        /// </summary>
        /// <typeparam name="T">The type of the message.</typeparam>
        /// <param name="message">The message instance to publish.</param>
        /// <returns>A Task representing the asynchronous operation.</returns>
        public async Task PublishAsync<T>(T message) where T : class
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(EasyNetQBus));
            }

            try
            {
                await _bus.PubSub.PublishAsync(message);
                Console.WriteLine($"Message of type {typeof(T).Name} published.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error publishing message of type {typeof(T).Name}: {ex.Message}");
                // Depending on requirements, you might want to re-throw or handle differently
                throw;
            }
        }

        /// <summary>
        /// Subscribes to messages of a specific type.
        /// </summary>
        /// <typeparam name="T">The type of the message to subscribe to.</typeparam>
        /// <param name="subscriptionId">A unique identifier for this subscription.</param>
        /// <param name="onMessage">An asynchronous function to handle incoming messages.</param>
        /// <returns>A Task representing the asynchronous operation.</returns>
        public async Task SubscribeAsync<T>(string subscriptionId, Func<T, Task> onMessage) where T : class
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(EasyNetQBus));
            }

            if (string.IsNullOrEmpty(subscriptionId))
            {
                throw new ArgumentNullException(nameof(subscriptionId), "Subscription ID cannot be null or empty.");
            }

            if (onMessage == null)
            {
                throw new ArgumentNullException(nameof(onMessage), "Message handler cannot be null.");
            }

            try
            {
                // EasyNetQ manages the subscription lifetime.
                // The returned ISubscriptionResult can be used to dispose the subscription later if needed.
                // For a simple wrapper, we might not expose it directly, but keep it in mind.
                await Task.Run(() => // Run subscription setup on a background thread
                {
                    _bus.PubSub.SubscribeAsync<T>(subscriptionId, onMessage);
                    Console.WriteLine($"Subscribed to messages of type {typeof(T).Name} with ID '{subscriptionId}'.");
                });

            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error subscribing to messages of type {typeof(T).Name} with ID '{subscriptionId}': {ex.Message}");
                // Depending on requirements, you might want to re-throw or handle differently
                throw;
            }
        }

        /// <summary>
        /// Disposes the EasyNetQ bus instance and releases resources.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposed)
            {
                if (disposing)
                {
                    // Dispose managed state (managed objects)
                    _bus?.Dispose();
                    Console.WriteLine("EasyNetQ bus disposed.");
                }

                // Free unmanaged resources (unmanaged objects) and override finalizer
                // Set large fields to null
                disposed = true;
            }
        }

        // // Override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~EasyNetQBus()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }
    }



    // Example Usage:
    /*
    // Define a simple message class (must be a class)
    public class MyMessage
    {
        public string Text { get; set; }
        public int Number { get; set; }
    }

    public class Program
    {
        public static async Task Main(string[] args)
        {
            // Replace with your actual RabbitMQ connection string
            string rabbitMqConnectionString = "host=localhost;username=guest;password=guest";

            try
            {
                using (var bus = new EasyNetQBus(rabbitMqConnectionString))
                {
                    // --- Subscriber Example ---
                    // Define the message handler
                    Func<MyMessage, Task> myMessageHandler = async (message) =>
                    {
                        Console.WriteLine($"Received message: Text='{message.Text}', Number={message.Number}");
                        // Simulate some async work
                        await Task.Delay(100);
                    };

                    // Subscribe to messages
                    await bus.SubscribeAsync<MyMessage>("my_subscription_id", myMessageHandler);

                    Console.WriteLine("Subscriber is listening. Press any key to publish messages...");
                    Console.ReadKey();

                    // --- Publisher Example ---
                    Console.WriteLine("\nPublishing messages...");

                    await bus.PublishAsync(new MyMessage { Text = "Hello from publisher 1!", Number = 1 });
                    await bus.PublishAsync(new MyMessage { Text = "Hello from publisher 2!", Number = 2 });

                    Console.WriteLine("Messages published. Press any key to exit.");
                    Console.ReadKey();

                } // The using statement ensures Dispose() is called
            }
            catch (ArgumentNullException ex)
            {
                Console.Error.WriteLine($"Configuration Error: {ex.Message}");
            }
            catch (EasyNetQException ex)
            {
                 Console.Error.WriteLine($"EasyNetQ Error: {ex.Message}");
                 Console.Error.WriteLine($"Ensure RabbitMQ is running and the connection string is correct.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred: {ex.Message}");
            }
        }
    }
    */

}

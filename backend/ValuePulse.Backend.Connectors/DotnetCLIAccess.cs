using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors
{
    public static class DotnetCLIAccess
    {
        /// <summary>
        /// Executes a specified .NET CLI command.
        /// </summary>
        /// <param name="arguments">The arguments to pass to the 'dotnet' command (e.g., "--version").</param>
        /// <returns>A tuple containing the standard output, standard error, and exit code of the process.</returns>
        public static (string StandardOutput, string StandardError, int ExitCode) ExecuteDotNetCommand(string arguments)
        {
            // Configure the process start information
            var processStartInfo = new ProcessStartInfo
            {
                FileName = "dotnet", // The executable to run
                Arguments = arguments, // The command arguments
                RedirectStandardOutput = true, // Capture the output stream
                RedirectStandardError = true,  // Capture the error stream
                UseShellExecute = false,     // Required for stream redirection
                CreateNoWindow = true,       // Don't create a visible window
            };

            // Use StringBuilder for efficient string concatenation
            var outputBuilder = new StringBuilder();
            var errorBuilder = new StringBuilder();
            int exitCode = -1; // Default exit code if process fails to start

            try
            {
                // Create and start the process
                using (var process = new Process { StartInfo = processStartInfo })
                {
                    // Use asynchronous reads to prevent deadlocks
                    process.OutputDataReceived += (sender, e) =>
                    {
                        if (e.Data != null)
                        {
                            // Use lock for thread safety when appending to StringBuilder from multiple threads
                            lock (outputBuilder)
                            {
                                outputBuilder.AppendLine(e.Data);
                            }
                        }
                    };
                    process.ErrorDataReceived += (sender, e) =>
                    {
                        if (e.Data != null)
                        {
                            // Use lock for thread safety when appending to StringBuilder from multiple threads
                            lock (errorBuilder)
                            {
                                errorBuilder.AppendLine(e.Data);
                            }
                        }
                    };

                    process.Start();

                    // Begin reading the output and error streams asynchronously
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    // Wait for the process to exit. You can add a timeout here if needed.
                    // e.g., process.WaitForExit(60000); // Wait for 60 seconds
                    process.WaitForExit();

                    exitCode = process.ExitCode; // Get the exit code
                }
            }
            catch (Exception ex)
            {
                // Handle exceptions, e.g., 'dotnet' not found or permission issues
                // Use lock for thread safety when appending to StringBuilder from exception handler
                lock (errorBuilder)
                {
                    errorBuilder.AppendLine($"\nError executing command: {ex.Message}");
                }
                exitCode = ex.HResult; // Use HResult as an error indicator
            }

            // Ensure builders are accessed safely after process exit if needed, though WaitForExit should synchronize.
            // Locks are primarily for the async event handlers.
            return (outputBuilder.ToString(), errorBuilder.ToString(), exitCode);
        }
    }
}

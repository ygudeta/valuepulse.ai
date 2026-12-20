using System;
using System.Net.Sockets;
using System.Text;

namespace ValuePulse.Backend.Connectors.Providers
{
    /// <summary>
    /// Turns a driver exception into one plain sentence that says what went wrong and what to try, with no stack trace and no
    /// secrets. The three causes people actually hit get their own wording: the host can't be reached, the credentials are
    /// refused, the database doesn't exist. Anything else keeps the driver's first line, shortened.
    /// </summary>
    public static class ConnectionErrorExplainer
    {
        public enum Cause { Unreachable, CredentialsRefused, UnknownDatabase, Other }

        public static Cause Classify(Exception ex)
        {
            var text = AllMessages(ex).ToLowerInvariant();
            if (HasSocketError(ex)
                || Has(text, "connection refused", "no such host", "name or service not known", "nodename nor servname", "unable to connect",
                    "timed out", "timeout", "the operation was canceled", "network is unreachable", "no route to host",
                    "temporary failure in name resolution", "host is unknown", "error while sending", "connection reset", "unexpected end of stream",
                    "failed to connect", "could not connect", "actively refused"))
            {
                // an HTTP/SQL answer that names the credentials wins over a socket word in the same text
                if (!Has(text, "access denied", "authentication failed", "password is incorrect")) return Cause.Unreachable;
            }
            if (Has(text, "access denied", "authentication failed", "password is incorrect", "wrong password", "invalid credentials", "code: 516",
                    "authentication_failed", "code: 193", "required_password", "401", "unauthorized"))
                return Cause.CredentialsRefused;
            if (Has(text, "unknown database", "database does not exist", "unknown_database", "code: 81", "error 1049")
                || (text.Contains("database", StringComparison.Ordinal) && text.Contains("does not exist", StringComparison.Ordinal)))
                return Cause.UnknownDatabase;
            return Cause.Other;
        }

        /// <param name="engine">"MariaDB", "ClickHouse"</param>
        public static string Explain(string engine, string? host, int port, string? database, Exception ex)
        {
            var where = string.IsNullOrWhiteSpace(host) ? "the server" : $"{host}:{port}";
            return Classify(ex) switch
            {
                Cause.Unreachable => $"{engine} at {where} can't be reached: check the host name and port, that the server is running, and that this network is allowed to connect to it.",
                Cause.CredentialsRefused => $"{engine} at {where} refused the user name or password: check the credentials, and that this user may connect from here.",
                Cause.UnknownDatabase => $"{engine} at {where} has no database named '{database}': check the database name.",
                _ => $"{engine} at {where} returned an error: {FirstLine(ex)}",
            };
        }

        private static bool Has(string text, params string[] needles)
        {
            foreach (var n in needles) if (text.Contains(n, StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool HasSocketError(Exception? ex)
        {
            for (; ex != null; ex = ex.InnerException)
                if (ex is SocketException) return true;
            return false;
        }

        private static string AllMessages(Exception? ex)
        {
            var sb = new StringBuilder();
            for (; ex != null; ex = ex.InnerException) sb.Append(ex.Message).Append(' ');
            return sb.ToString();
        }

        private static string FirstLine(Exception ex)
        {
            var line = (ex.Message ?? "").Split('\n', '\r')[0].Trim();
            if (line.Length > 200) line = line[..200] + "…";
            return line.Length == 0 ? "no details were given." : line;
        }
    }
}

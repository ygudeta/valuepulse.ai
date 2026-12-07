"""Error text that is safe to return from the API.

sqlglot's own errors (ParseError, TokenError, OptimizeError, UnsupportedError, …) describe the caller's SQL — line,
column, the token it stopped at — and callers rely on that text (the backend reads "Line N, Col: M" from syntax errors),
so they are returned as they are. Anything else is an internal failure: it is logged here with its traceback and the
caller gets a generic message, so internals (paths, object reprs, library state) never leave the service.
"""
import logging

from sqlglot.errors import SqlglotError

log = logging.getLogger("sqlglot_api")

INTERNAL_ERROR = "internal error while processing the SQL (details are in the sqlglot service log)"


def public_error(e: BaseException) -> str:
    if isinstance(e, SqlglotError):
        return str(e)
    log.error("unexpected %s", type(e).__name__, exc_info=e)
    return INTERNAL_ERROR

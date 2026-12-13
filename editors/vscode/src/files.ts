/**
 * The files whose changes on disk the language server is told of: scripts, which change the
 * problems of the scripts that import them, and host descriptions (`smolt-host.json`), which
 * give the scripts below them a host's globals, modules and types.
 */
export const watchedFiles = "**/{*.smolt,*.lox,smolt-host.json}";

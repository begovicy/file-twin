# Security

Report vulnerabilities through private GitHub vulnerability reporting. File Twin is read-only with respect to selected source files, apart from normal filesystem access-time effects. It writes only a new requested report file. No network connection or file deletion is implemented. Do not scan untrusted filesystem trees, devices or FIFOs. Timestamp checks are not an adversarial snapshot guarantee; directory aliases and concurrent filesystem changes are not fully isolated. Reports contain relative file paths and hashes. No independent security audit has been performed.

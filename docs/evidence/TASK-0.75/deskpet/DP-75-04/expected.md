# DP-75-04 - expected

Unit proves applied_normalized{requested=50K, read_back=51200}. Live disposable run reported settings.applied{status=engine_error} because the added torrent GID was paused/inactive when applied; production wiring code (ChangeOptionAsync/GetOptionsAsync) is in place but the live exit gate is not yet proven.

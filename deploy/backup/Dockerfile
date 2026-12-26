# Backup sidecar: the scripts in scripts/ with the PostgreSQL 16 client tools. Context: repository root.
# The Debian-based image already has bash and the GNU tools the scripts use; the encrypted copy outside the server (offsite.sh)
# needs gpg and an https client.
FROM postgres:16
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl gpg && rm -rf /var/lib/apt/lists/*
COPY scripts/backup.sh scripts/restore.sh scripts/verify-restore.sh scripts/backup-drill.sh /opt/rajex/
COPY deploy/backup/run.sh deploy/backup/offsite.sh /opt/rajex/
RUN chmod 0755 /opt/rajex/*.sh && mkdir -p /backups /backup-status && chown postgres:postgres /backups /backup-status
LABEL org.opencontainers.image.title="rajex-backup"
USER postgres
WORKDIR /backups
HEALTHCHECK --interval=5m --start-period=10s CMD ["/opt/rajex/run.sh", "health"]
ENTRYPOINT ["/opt/rajex/run.sh"]
CMD ["schedule"]

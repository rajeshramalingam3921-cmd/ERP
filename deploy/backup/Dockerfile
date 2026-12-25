# Backup sidecar: the scripts in scripts/ with the PostgreSQL 16 client tools. Context: repository root.
# The Debian-based image already has bash and the GNU tools the scripts use, so nothing is installed.
FROM postgres:16
COPY scripts/backup.sh scripts/restore.sh scripts/verify-restore.sh scripts/backup-drill.sh /opt/rajex/
COPY deploy/backup/run.sh /opt/rajex/run.sh
RUN chmod 0755 /opt/rajex/*.sh && mkdir -p /backups /backup-status && chown postgres:postgres /backups /backup-status
LABEL org.opencontainers.image.title="rajex-backup"
USER postgres
WORKDIR /backups
HEALTHCHECK --interval=5m --start-period=10s CMD ["/opt/rajex/run.sh", "health"]
ENTRYPOINT ["/opt/rajex/run.sh"]
CMD ["schedule"]

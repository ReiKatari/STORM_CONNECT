FROM rust:1.85-slim-bookworm AS build
WORKDIR /src
COPY Cargo.toml ./
COPY crates/storm-connect-protocol ./crates/storm-connect-protocol
COPY crates/storm-connect-relay ./crates/storm-connect-relay
# Minimal workspace stub for non-relay members so cargo workspace resolves cleanly
RUN mkdir -p crates/storm-connect-core/src crates/storm-connect-desktop/src && \
    printf '[package]\nname = "storm-connect-core"\nversion = "2.0.0"\nedition = "2021"\n' > crates/storm-connect-core/Cargo.toml && \
    printf 'pub fn stub() {}\n' > crates/storm-connect-core/src/lib.rs && \
    printf '[package]\nname = "storm-connect-desktop"\nversion = "2.0.0"\nedition = "2021"\n' > crates/storm-connect-desktop/Cargo.toml && \
    printf 'fn main() {}\n' > crates/storm-connect-desktop/src/main.rs && \
    cargo build --release --bin storm-connect-relay

FROM debian:bookworm-slim AS final
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl && \
    rm -rf /var/lib/apt/lists/* && \
    useradd --system --create-home --shell /usr/sbin/nologin app
WORKDIR /app
COPY --from=build /src/target/release/storm-connect-relay /app/storm-connect-relay
RUN chown -R app:app /app
USER app
ENV PORT=7443
ENV STORM_RELAY_UDP_PORT=7444
EXPOSE 7443/tcp
EXPOSE 7444/udp
HEALTHCHECK --interval=30s --timeout=5s --start-period=5s --retries=3 \
    CMD curl -fsS http://127.0.0.1:7443/health || exit 1
ENTRYPOINT ["/app/storm-connect-relay"]

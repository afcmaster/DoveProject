# dove-lab: build with the Go toolchain, run from an empty image (no shell, no OS packages).
FROM golang:1.24-alpine AS build
WORKDIR /src
COPY go.mod main.go ./
RUN CGO_ENABLED=0 go build -trimpath -ldflags="-s -w" -o /dovelab .

FROM scratch
COPY --from=build /dovelab /dovelab
USER 65534:65534
EXPOSE 8080
ENTRYPOINT ["/dovelab"]

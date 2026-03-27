<!-- Claude: 현재 MEMORY.md/go.md/client.md에 연결되지 않은 문서. 차후 필요 시 go.md에 연결할 것. -->

# runner HOWTO

## PROBLEMS in Visual Studio Code

It reports two problems like,

... error while importing fyne.io/fyne/v2/app: build constraints exclude all go files in ...

Installing gcc removes the problems.

## Execute

There are no command line arguments.

eg) runner.exe

Configuration files(.yml) need two parts

```
runner/
├─ config/      # runner own configurations
├─ cmd/         # bunch of running commands
├─ runner.exe   # execute
```

runner/logs directory is derived when you run runner.

### Configuration

If you have your own settings, Put that settings in config/local.yml file that is not versioned.

## Build

This program using fyne.io gui library. [reference](https://docs.fyne.io/started/)

go build -ldflags="-H windowsgui" -o runner.exe

### Prerequisite

- gcc: [reference](https://www.msys2.org/)
    1. install [msys2](https://github.com/msys2/msys2-installer/releases/download/2024-01-13/msys2-x86_64-20240113.exe)
    2. At mingw-w64-ucrt run below command
    ```
    pacman -S mingw-w64-ucrt-x86_64-gcc
    ```
    3. add gcc bin path to `PATH` environment variable. Usually `C:\msys64\ucrt64\bin`

## Troubleshoot

### reboot

When this app build without reboot, it'l be resulted some go constraints error. This problem can be resolved by rebooting

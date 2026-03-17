package process

import (
	"bufio"
	"fmt"
	"fs1/common/zapper"
	"fs1/runner/gconf"
	"os"
	"os/exec"
	"path"
)

type FOnFinished func(exitcode int, err error)

type FProcess struct {
	cmd *exec.Cmd
}

func (this *FProcess) IsFinished() bool {
	return this.cmd.ProcessState != nil && this.cmd.ProcessState.Exited()
}

func (this *FProcess) State() string {
	return this.cmd.ProcessState.String()
}

func (this *FProcess) ExitCode() int {
	if this.cmd.ProcessState == nil {
		// Process is not finished
		return -1
	}

	return this.cmd.ProcessState.ExitCode()
}

func (this *FProcess) IsExitSuccess() bool {
	return this.ExitCode() == 0
}

func (this *FProcess) Kill() error {
	return this.cmd.Process.Kill()
}

func (this *FProcess) PID() int {
	return this.cmd.Process.Pid
}

func (this *FProcess) ShowLog() {
	logFile := path.Join(gconf.RunLogPath, fmt.Sprintf("%d.log", this.cmd.Process.Pid))
	exec.Command("code", logFile).Start()
}

func CreateProcess(wait bool, dir string, args []string, callback FOnFinished) (*FProcess, error) {

	zapper.Debug("Creating process", "dir", dir, "args", args)

	cmdRun := exec.Command(args[0], args[1:]...)
	cmdRun.Env = os.Environ()
	cmdRun.Dir = dir

	stderr, err := cmdRun.StderrPipe()
	if err != nil {
		zapper.Debug("Error creating stderr pipe", "err", err)
		callback(0, err)
		return nil, err
	}

	stdout, err := cmdRun.StdoutPipe()
	if err != nil {
		zapper.Debug("Error creating stdout pipe", "err", err)
		callback(0, err)
		return nil, err
	}

	err = cmdRun.Start()
	if err != nil {
		zapper.Debug("Error starting command", "err", err)
		callback(0, err)
		return nil, err
	}

	processLogFile := path.Join(gconf.RunLogPath, fmt.Sprintf("%d.log", cmdRun.Process.Pid))
	logFile, err := os.OpenFile(processLogFile, os.O_CREATE|os.O_WRONLY|os.O_TRUNC, 0644)
	if err != nil {
		zapper.Debug("Error creating log file", "err", err)
		callback(0, err)
		return nil, err
	}

	logFile.WriteString(fmt.Sprintf("Directory: %s\n", dir))
	logFile.WriteString(fmt.Sprintf("Command: %s\n", args))

	go func() {
		defer logFile.Close()

		streamOut := bufio.NewReader(stdout)
		for {
			line, _, err := streamOut.ReadLine()
			if err != nil {
				break
			}
			logFile.Write(line)
			logFile.Write([]byte("\n"))
		}

		streamErr := bufio.NewReader(stderr)
		for {
			line, _, err := streamErr.ReadLine()
			if err != nil {
				break
			}
			logFile.Write(line)
			logFile.Write([]byte("\n"))
		}

		if err = cmdRun.Wait(); err != nil {
			logFile.WriteString(err.Error() + "\n")
			callback(cmdRun.ProcessState.ExitCode(), err)
			return
		}

		callback(cmdRun.ProcessState.ExitCode(), err)
	}()

	return &FProcess{cmdRun}, nil
}

func CleanOnStart() error {
	err := os.MkdirAll(gconf.RunLogPath, 0755)
	if err != nil {
		return err
	}

	if !gconf.CleanOnStart {
		return nil
	}

	// Remove all files in the log directory
	files, err := os.ReadDir(gconf.RunLogPath)
	if err != nil {
		return err
	}
	for _, file := range files {
		err = os.Remove(path.Join(gconf.RunLogPath, file.Name()))
		if err != nil {
			return err
		}
	}

	return nil
}

func RunProcess(dir string, args []string) ([]byte, error) {
	cmd := exec.Command(args[0], args[1:]...)
	cmd.Dir = dir

	stdout, err := cmd.Output()
	if err != nil {
		return nil, err
	}

	return stdout, nil
}

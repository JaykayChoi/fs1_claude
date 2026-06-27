package cvar

// Unit tests for the cvar file-path resolution (the #3a shared-file rule). This is the
// one piece of NON-trivial logic the cvar-extraction added: a bare filename resolves
// under ./config (lobbyd's convention), while a value with a path separator is used
// as-is so realmd can point at lobbyd's shared cvar yml. The rest of the package is a
// behavior-preserving move covered by the lobbyd/realmd/genv consumers + the build.

import (
	"path/filepath"
	"testing"
)

func TestCvarFileTarget(t *testing.T) {
	cases := []struct {
		name     string
		filename string
		want     string
	}{
		{
			name:     "bare filename resolves under ./config (lobbyd convention)",
			filename: "default_cvar.yml",
			want:     filepath.Join("config", "default_cvar.yml"),
		},
		{
			name:     "relative path with forward slash used as-is (realmd -> shared lobbyd file)",
			filename: "../lobbyd/config/default_cvar.yml",
			want:     "../lobbyd/config/default_cvar.yml",
		},
		{
			name:     "path with backslash separator used as-is (Windows)",
			filename: `config\kr_live_cvar.yml`,
			want:     `config\kr_live_cvar.yml`,
		},
		{
			name:     "subdir with forward slash used as-is (not re-joined under config)",
			filename: "sub/x.yml",
			want:     "sub/x.yml",
		},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			if got := cvarFileTarget(tc.filename); got != tc.want {
				t.Fatalf("cvarFileTarget(%q): want %q, got %q", tc.filename, tc.want, got)
			}
		})
	}
}

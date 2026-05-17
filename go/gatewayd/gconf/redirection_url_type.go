package gconf

type RedirectionUrlType int

const (
	Review = iota
	Live
)
const MaxRedirectionUrlType = 2

func (p RedirectionUrlType) String() string {
	switch p {
	case Review:
		return "Review"
	case Live:
		return "Live"
	default:
		return ""
	}
}

package hub

import (
	"bytes"
	"encoding/csv"
	"fmt"
	"io"
	"fs1/cms/csvdec"
	"fs1/codegen/schema"
	"fs1/common/zapper"
	ahocorasick "fs1/pushd/aho_corasick"
	"fs1/pushd/gconf"
	"os"
	"strings"
	"unicode/utf8"
)

type EMatchType int
type EFilterType int

const (
	EMatchWhole EMatchType = iota
	EMatchPartial
	EMatchMax
)

const (
	EFilterChat EFilterType = iota
	EFilterName
	EFilterMax
)

type FWordFilter struct {
	filterType EFilterType
	// Whole matching filter
	whole *ahocorasick.AhoCorasick
	// partial matching filter
	partial *ahocorasick.AhoCorasick
}

var (
	// forbidden word list
	forbiddenWords *[EFilterMax][EMatchMax][]string
)

func newWordFilters() (*FWordFilter, *FWordFilter, error) {
	words, err := loadforbiddenWords()
	if err != nil {
		return nil, nil, err
	}

	chatFilter := &FWordFilter{
		filterType: EFilterChat,
		whole:      newMatchFilter(words[EFilterChat][EMatchWhole], true),
		partial:    newMatchFilter(words[EFilterChat][EMatchPartial], false),
	}
	nameFilter := &FWordFilter{
		filterType: EFilterName,
		whole:      newMatchFilter(words[EFilterName][EMatchWhole], true),
		partial:    newMatchFilter(words[EFilterName][EMatchPartial], false),
	}

	forbiddenWords = words

	return chatFilter, nameFilter, nil
}

func newMatchFilter(wordList []string, matchOnlyWholeWords bool) *ahocorasick.AhoCorasick {
	builder := ahocorasick.NewAhoCorasickBuilder(ahocorasick.Opts{
		AsciiCaseInsensitive: true,
		MatchOnlyWholeWords:  matchOnlyWholeWords,
		MatchKind:            ahocorasick.LeftMostLongestMatch,
		DFA:                  true,
	})
	ac := builder.Build(wordList)

	return &ac
}

func loadforbiddenWords() (*[EFilterMax][EMatchMax][]string, error) {
	var badWords [EFilterMax][EMatchMax][]string

	for i := 0; i < int(EFilterMax); i++ {
		for j := 0; j < int(EMatchMax); j++ {
			badWords[i][j] = make([]string, 0)
		}
	}

	// Open the file
	f, err := os.Open(gconf.BlockedTextPath)
	if err != nil {
		return nil, err
	}
	defer f.Close()

	bytesUTF8BOM := make([]byte, 3)
	if _, err := io.ReadAtLeast(f, bytesUTF8BOM, 3); err == nil {
		if !bytes.Equal(bytesUTF8BOM, []byte{0xEF, 0xBB, 0xBF}) {
			f.Seek(0, 0)
		}
	}

	reader := csvdec.NewReadIter(csv.NewReader(f))

	for {
		var row schema.FBlockedTextRow
		if err := reader.Get(&row); err == io.EOF {
			break
		} else if err != nil {
			return nil, fmt.Errorf("loading loadforbiddenWords failed :%w", err)
		}

		if len(row.Utf8Str) == 0 {
			zapper.Debug("empty utf8 string")
			continue
		}

		if row.PartialMatch {
			badWords[EFilterName][EMatchPartial] = append(badWords[EFilterName][EMatchPartial], row.Utf8Str)
		} else {
			badWords[EFilterName][EMatchWhole] = append(badWords[EFilterName][EMatchWhole], row.Utf8Str)
		}

		if row.CheckChat {
			if row.PartialMatch {
				badWords[EFilterChat][EMatchPartial] = append(badWords[EFilterChat][EMatchPartial], row.Utf8Str)
			} else {
				badWords[EFilterChat][EMatchWhole] = append(badWords[EFilterChat][EMatchWhole], row.Utf8Str)
			}
		}
	}

	return &badWords, nil
}

func GetSizeOfForbiddenWords(filterType EFilterType, matchType EMatchType) int {
	return len(forbiddenWords[filterType][matchType])
}

func GetForbiddenWords(filterType EFilterType, matchType EMatchType, slot int) string {
	if slot < 0 && slot >= len(forbiddenWords[filterType][matchType]) {
		return ""
	}
	return forbiddenWords[filterType][matchType][slot]
}

func (this *FWordFilter) ReplaceAll(haystack string) string {
	// Whole matching
	wr := ahocorasick.NewReplacer(this.whole)
	replaced := wr.ReplaceAllFunc(haystack, func(match ahocorasick.Match) (string, bool) {
		pattern := GetForbiddenWords(this.filterType, EMatchWhole, match.Pattern())
		replaceTxt := strings.Repeat("*", utf8.RuneCountInString(pattern))
		return replaceTxt, true
	})

	// Partial matching
	pr := ahocorasick.NewReplacer(this.partial)
	output := pr.ReplaceAllFunc(replaced, func(match ahocorasick.Match) (string, bool) {
		pattern := GetForbiddenWords(this.filterType, EMatchPartial, match.Pattern())
		replaceTxt := strings.Repeat("*", utf8.RuneCountInString(pattern))
		return replaceTxt, true
	})

	return output
}

func (this *FWordFilter) IsForbidden(reqName string) bool {
	iter := this.whole.Iter(reqName)
	for next := iter.Next(); next != nil; next = iter.Next() {
		return true
	}

	iter2 := this.partial.Iter(reqName)
	for next := iter2.Next(); next != nil; next = iter2.Next() {
		return true
	}

	return false
}

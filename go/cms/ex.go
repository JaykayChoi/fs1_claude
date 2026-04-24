package cms

// EnumTextByEnum maps enum string name → display texts slice.
// Built by postLoad(); use instead of iterating EnumTextArr.
var EnumTextByEnum map[string][]string

func postLoad() error {
	if err := loadEnumText(); err != nil {
		return err
	}
	return nil
}

func loadEnumText() error {
	EnumTextByEnum = make(map[string][]string, len(EnumTextArr))
	for _, row := range EnumTextArr {
		EnumTextByEnum[row.Enum] = row.Texts
	}
	return nil
}

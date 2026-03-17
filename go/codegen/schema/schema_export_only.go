package schema

type FBlockedTextRow struct {
	No            int
	ProvideerType int
	Utf8Str       string
	PartialMatch  bool
	CheckChat     bool
}

func GetBlockedTextSchema(sheetName string) *FCmsStructSchema {
	ret := &FCmsStructSchema{
		name:   sheetName,
		Export: "server",
		Fields: []FCmsFieldSchema{
			{Name: "No", Type: "int32"},
			{Name: "ProviderType", Type: "int32"},
			{Name: "Utf8Str", Type: "string"},
			{Name: "PartialMatch", Type: "bool"},
			{Name: "CheckChat", Type: "bool"},
		},
	}
	ret.idField = &ret.Fields[0]
	return ret
}

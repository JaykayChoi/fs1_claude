package container

import (
	"slices"

	"golang.org/x/exp/constraints"
)

func MapToSlice[M ~map[K]V, S []V, K comparable, V any](src M) S {
	output := make(S, 0, len(src))

	for _, v := range src {
		output = append(output, v)
	}

	return output
}

func MapToSliceFunc[M ~map[K]V1, S []V2, K comparable, V1 any, V2 any](src M, tf func(V1) V2) S {
	output := make(S, 0, len(src))

	for _, v1 := range src {
		v2 := tf(v1)
		output = append(output, v2)
	}

	return output
}

func MapKeyToSlice[M ~map[K]V, S []K, K comparable, V any](src M) S {
	output := make(S, 0, len(src))

	for k := range src {
		output = append(output, k)
	}

	return output
}

func MapKeyToSliceFunc[M ~map[K1]V, S []K2, K1 comparable, K2 comparable, V any](src M,
	tf func(K1) K2) S {

	output := make(S, 0, len(src))

	for k1 := range src {
		k2 := tf(k1)
		output = append(output, k2)
	}

	return output
}

func TransformSlice[S1 ~[]V1, S2 []V2, V1 any, V2 any](src S1, tf func(V1) V2) S2 {
	output := make(S2, len(src))

	for i, v1 := range src {
		v2 := tf(v1)
		output[i] = v2
	}

	return output
}

func MergeAddMap[M1 ~map[K]V, M2 ~map[K]V, K comparable, V constraints.Integer](dst M1, src M2) {
	for k, v := range src {
		dst[k] += v
	}
}

func AddUniqueToSlice[S ~[]V, V comparable](src S, elem V) S {
	if slices.Contains(src, elem) {
		return src
	}

	return append(src, elem)
}

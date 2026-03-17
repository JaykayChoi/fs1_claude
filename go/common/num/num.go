package num

import (
	"fmt"
	"math"
	"slices"
	"sort"
	"strconv"
	"strings"

	"golang.org/x/exp/constraints"
)

func CountZeroDigit(n int) int {
	// Handle the case when n is zero separately
	if n == 0 {
		return 1
	}

	// Ensure n is positive
	if n < 0 {
		n = -n
	}

	// Initialize a variable to count zero digits
	zeroCount := 0

	// Iterate through each digit using modulo operation
	for n > 0 {
		// Check if the last digit is zero
		if n%10 == 0 {
			zeroCount++
		}

		// Move to the next digit by dividing by 10
		n /= 10
	}

	return zeroCount
}

func ExtractDigitsAsInt(display string) (int, error) {
	// get only digits from the display and convert to int
	var val int
	for _, c := range display {
		if c >= '0' && c <= '9' {
			val = val*10 + int(c-'0')
		}
	}
	return val, nil
}

func Min[T constraints.Ordered](a, b T) T {
	if a < b {
		return a
	}
	return b
}

func Max[T constraints.Ordered](a, b T) T {
	if a < b {
		return b
	}
	return a
}

func Clamp[T constraints.Ordered](v, left, right T) T {
	if v < left {
		return left
	}
	if v > right {
		return right
	}
	return v
}

func Sum[T constraints.Ordered](numbers []T) T {
	var total T
	for _, num := range numbers {
		total += num
	}
	return total
}

func Mean(input []float64) float64 {
	l := len(input)

	if l == 0 {
		return math.NaN()
	}

	sum := Sum(input)

	return sum / float64(l)
}

func Median(input []float64) float64 {
	var median float64

	// Start by sorting a copy of the slice
	c := slices.Clone(input)
	sort.Float64s(c)

	// No math is needed if there are no numbers
	// For even numbers we add the two middle numbers
	// and divide by two using the mean function above
	// For odd numbers we just use the middle number
	l := len(c)
	if l == 0 {
		return math.NaN()
	} else if l%2 == 0 {
		median = Mean(c[l/2-1 : l/2+1])
	} else {
		median = c[l/2]
	}

	return median
}

// lerp float64 by alpha
func LerpFloat64(a, b, alpha float64) float64 {
	return a + alpha*(b-a)
}

func FormatLargeFloat64(val float64) string {
	suffixes := []string{"", "K", "M", "G", "T", "P", "E", "Z", "Y"}
	magnitude := 1_000.0

	for i, suffix := range suffixes {
		if val < magnitude {
			if i == 0 {
				return strconv.FormatFloat(val, 'f', 0, 64)
			}
			return strconv.FormatFloat(val, 'f', 2, 64) + suffix
		}
		val /= magnitude
	}
	return strconv.FormatFloat(val, 'f', 2, 64) + "E"
}

func FormatLargeFloat64Math(val float64) string {
	/*
		K for kilo (10^3)
		M for mega (10^6)
		G for giga (10^9)
		T for tera (10^12)
		P for peta (10^15)
		E for exa (10^18)
		Z for zetta (10^21)
		Y for yotta (10^24)
		R for ronna (10^27)
		Q for quetta (10^30)
	*/
	suffixes := []string{"", "K", "M", "G", "T", "P", "E", "Z", "Y", "R", "Q"}
	magnitude := 1_000.0

	if val < magnitude {
		return strconv.FormatFloat(val, 'f', 0, 64)
	}

	// Calculate the order of magnitude
	order := math.Floor(math.Log10(val) / 3)
	if order >= float64(len(suffixes)) {
		order = float64(len(suffixes) - 1)
	}

	// Scale the value
	scaledVal := val / math.Pow(magnitude, order)
	return strconv.FormatFloat(scaledVal, 'f', 2, 64) + suffixes[int(order)]
}

func ToVersionNumber(version string) ([3]int, error) {
	parts := strings.Split(version, ".")
	if len(parts) != 3 {
		return [3]int{}, fmt.Errorf("invalid version format: %s", version)
	}

	var result [3]int
	for i, part := range parts {
		num, err := strconv.Atoi(part)
		if err != nil {
			return [3]int{}, fmt.Errorf("invalid version number: %s", part)
		}
		result[i] = num
	}

	return result, nil
}

func ToVersionString(version *[3]int) string {
	return fmt.Sprintf("%d.%d.%d", version[0], version[1], version[2])
}

// FromCurrency parses a currency string with commas to int64
func FromCurrency(s string) (int, error) {
	// Remove non-number prefix
	cleanStr := strings.TrimLeft(s, "$￦")
	// Remove commas from the string
	cleanStr = strings.ReplaceAll(cleanStr, ",", "")
	// Parse the cleaned string to int64
	v, err := strconv.ParseInt(cleanStr, 10, 64)
	return int(v), err
}

func FromCurrencyToFloat64(s string) (float64, error) {
	// Remove commas from the string
	cleanStr := strings.ReplaceAll(s, ",", "")
	// Parse the cleaned string to float64
	v, err := strconv.ParseFloat(cleanStr, 64)
	return v, err
}

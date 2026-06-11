package random

import (
	crand "crypto/rand"
	"encoding/binary"
	"fs1/common/num"
	rand2 "math/rand/v2"
	"sync"
)

type FGen struct {
	rng    *rand2.Rand
	pcg    *rand2.PCG
	locker sync.Locker
	seed1  uint64
	seed2  uint64
}

type iGen interface {
	Uint32() uint32
	Intn(n int) int
	Int64N(n int64) int64
	Float64() float64
}

type fNoOpLocker struct {
}

// gGen backs all package-level random funcs (random.Intn, random.Range, …).
// It is a fully-seeded *FGen (NOT the math/rand/v2 global source), so bare-func
// rolls participate in the same seed/snapshot machinery as explicit FGen draws
// and are reproducible under SetSeed/SetState. It is initialized in init().
//
// PCG is NOT cryptographically secure. Anything security-sensitive (tokens,
// nonces, session ids) MUST use crypto/rand, never this package.
var gGen *FGen

func NewLocked() *FGen {
	gen := &FGen{}
	gen.locker = &sync.Mutex{}
	gen.pcg, gen.seed1, gen.seed2 = newRng()
	gen.rng = rand2.New(gen.pcg)
	return gen
}

func NewUnlocked() *FGen {
	gen := &FGen{}
	gen.locker = fNoOpLocker{}
	gen.pcg, gen.seed1, gen.seed2 = newRng()
	gen.rng = rand2.New(gen.pcg)
	return gen
}

func NewLockedWith(seed1, seed2 uint64) *FGen {
	gen := &FGen{}
	gen.locker = &sync.Mutex{}
	gen.pcg = newRngWith(seed1, seed2)
	gen.seed1, gen.seed2 = seed1, seed2
	gen.rng = rand2.New(gen.pcg)
	return gen
}

func NewUnlockedWith(seed1, seed2 uint64) *FGen {
	gen := &FGen{}
	gen.locker = fNoOpLocker{}
	gen.pcg = newRngWith(seed1, seed2)
	gen.seed1, gen.seed2 = seed1, seed2
	gen.rng = rand2.New(gen.pcg)
	return gen
}

func Uint32() uint32 {
	return gGen.Uint32()
}

// [0, n)
func Intn(n int) int {
	return gGen.Intn(n)
}

// [min, max)
func Range(min, max int) int {
	return rangeWith(gGen, min, max)
}

// [min, max]
func RangeInc(min, max int) int {
	return rangeIncWith(gGen, min, max)
}

// [0, n)
func Int64N(n int64) int64 {
	return gGen.Int64N(n)
}

// [min, max)
func Range64(min, max int64) int64 {
	return range64With(gGen, min, max)
}

// [min, max]
func Range64Inc(min, max int64) int64 {
	return range64IncWith(gGen, min, max)
}

// [0.0, 1.0)
func Float64() float64 {
	return gGen.Float64()
}

func RollFloat64(winRatio float64) bool {
	return rollFloat64With(gGen, winRatio)
}

func RangeFloat64(min, max float64) float64 {
	return rangeFloat64With(gGen, min, max)
}

// random alphabet string of given length
func Alphabet(length int) string {
	return alphabetWith(gGen, length)
}

func KoNicknameAuto(length int) string {
	return lowerAlphabetWith(gGen, 1) + lowerAlphaNumericWith(gGen, length-1)
}

func GlobalNicknameAuto(length int) string {
	return numericWith(gGen, 1) + lowerAlphaNumericWith(gGen, length-1)
}

func Shuffle[T any](slice []T) {
	ShuffleWith(gGen, slice)
}

func ToShuffledSlice[T any](source []T) []T {
	return ToShuffledSliceWith(gGen, source)
}

func PickItem[T any](items []T) T {
	return PickItemWith(gGen, items)
}

func PickItems[T any](items []T, count int) []T {
	return PickItemsWith(gGen, items, count)
}

func GenSeed() (uint64, uint64) {
	b := make([]byte, 16)
	for {
		crand.Read(b)
		seed1, seed2 := GenSeedFromBytes(b)
		if seed1 != 0 || seed2 != 0 {
			return seed1, seed2
		}
	}
}

func GenSeedFromBytes(b []byte) (uint64, uint64) {
	if len(b) != 16 {
		panic("invalid seed bytes")
	}

	seed1 := binary.BigEndian.Uint64(b[:8])
	seed2 := binary.BigEndian.Uint64(b[8:])
	return seed1, seed2
}

// Seed/State read, and SetSeed/SetState/ResetSeed/RestoreSeed mutate, the same
// PCG state that the draw methods (Uint32/Intn/…) read under this.locker. They
// MUST take the lock too — otherwise a concurrent reseed races a live draw
// (data race on the PCG, and a -race failure).
func (this *FGen) Seed() (uint64, uint64) {
	this.locker.Lock()
	defer this.locker.Unlock()

	return this.seed1, this.seed2
}

func (this *FGen) SetSeed(seed1, seed2 uint64) {
	this.locker.Lock()
	defer this.locker.Unlock()

	this.seed1, this.seed2 = seed1, seed2
	this.pcg.Seed(seed1, seed2)
}

func (this *FGen) State() []byte {
	this.locker.Lock()
	defer this.locker.Unlock()

	b, err := this.pcg.MarshalBinary()
	if err != nil || len(b) != 20 {
		panic("impossible")
	}

	return b
}

func (this *FGen) SetState(b []byte) {
	this.locker.Lock()
	defer this.locker.Unlock()

	err := this.pcg.UnmarshalBinary(b)
	if err != nil {
		panic("impossible")
	}
}

func (this *FGen) ResetSeed() {
	this.locker.Lock()
	defer this.locker.Unlock()

	this.seed1, this.seed2 = GenSeed()
	this.pcg.Seed(this.seed1, this.seed2)
}

func (this *FGen) RestoreSeed() {
	this.locker.Lock()
	defer this.locker.Unlock()

	this.pcg.Seed(this.seed1, this.seed2)
}

func (this *FGen) Uint32() uint32 {
	this.locker.Lock()
	defer this.locker.Unlock()

	return this.rng.Uint32()
}

func (this *FGen) Intn(n int) int {
	this.locker.Lock()
	defer this.locker.Unlock()

	return this.rng.IntN(n)
}

func (this *FGen) Int64N(n int64) int64 {
	this.locker.Lock()
	defer this.locker.Unlock()

	return this.rng.Int64N(n)
}

func (this *FGen) Float64() float64 {
	this.locker.Lock()
	defer this.locker.Unlock()

	return this.rng.Float64()
}

func (this *FGen) RollFloat64(winRatio float64) bool {
	return rollFloat64With(this, winRatio)
}

func (this *FGen) Range(min, max int) int {
	return rangeWith(this, min, max)
}

func (this *FGen) RangeInc(min, max int) int {
	return rangeIncWith(this, min, max)
}

func (this *FGen) RangeFloat64(min, max float64) float64 {
	return rangeFloat64With(this, min, max)
}

func (this *FGen) Alphabet(length int) string {
	return alphabetWith(this, length)
}

func (this *FGen) Integer32(length, min, max int) []int32 {
	return integer32With(this, length, min, max)
}

func (this *FGen) Roll10K(winRatio int32) bool {
	return roll10KWith(this, winRatio)
}

func (this *FGen) Index(weights []int32) int {
	totalWeight := num.Sum(weights)
	return indexWithTotalWith(this, int(totalWeight), weights)
}

// total weight is promised as 10,000
func (this *FGen) Index10K(weights []int32) int {
	return indexWithTotalWith(this, 10_000, weights)
}

// total weight is promised as 10,000,000
func (this *FGen) Index10M(weights []int32) int {
	return indexWithTotalWith(this, 10_000_000, weights)
}

func (this *FGen) IndexWithTotal(totalWeight int, weights []int32) int {
	return indexWithTotalWith(this, totalWeight, weights)
}

func (fNoOpLocker) Lock()   {}
func (fNoOpLocker) Unlock() {}

func rangeWith(gen iGen, min, max int) int {
	return gen.Intn(max-min) + min
}

func rangeIncWith(gen iGen, min, max int) int {
	return gen.Intn(max-min+1) + min
}

func range64With(gen iGen, min, max int64) int64 {
	return gen.Int64N(max-min) + min
}

func range64IncWith(gen iGen, min, max int64) int64 {
	return gen.Int64N(max-min+1) + min
}

func rangeFloat64With(gen iGen, min, max float64) float64 {
	return min + gen.Float64()*(max-min)
}

func rollFloat64With(gen iGen, winRatio float64) bool {
	randomWeight := gen.Float64()
	return randomWeight < winRatio
}

func alphabetWith(gen iGen, length int) string {
	const alphabet string = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ"

	result := make([]byte, length)

	// Generate random characters and compose the string
	for i := 0; i < length; i++ {
		result[i] = alphabet[gen.Intn(len(alphabet))]
	}

	return string(result)
}

func capitalAlphabetWith(gen iGen, length int) string {
	const alphabet string = "ABCDEFGHIJKLMNOPQRSTUVWXYZ"

	result := make([]byte, length)

	// Generate random characters and compose the string
	for i := 0; i < length; i++ {
		result[i] = alphabet[gen.Intn(len(alphabet))]
	}

	return string(result)
}

func lowerAlphabetWith(gen iGen, length int) string {
	const alphabet string = "abcdefghijklmnopqrstuvwxyz"

	result := make([]byte, length)

	// Generate random characters and compose the string
	for i := 0; i < length; i++ {
		result[i] = alphabet[gen.Intn(len(alphabet))]
	}

	return string(result)
}

func numericWith(gen iGen, length int) string {
	const numeric string = "0123456789"

	result := make([]byte, length)

	// Generate random characters and compose the string
	for i := 0; i < length; i++ {
		result[i] = numeric[gen.Intn(len(numeric))]
	}

	return string(result)
}

func lowerAlphaNumericWith(gen iGen, length int) string {
	const alphanumeric string = "0123456789abcdefghijklmnopqrstuvwxyz"

	result := make([]byte, length)

	// Generate random characters and compose the string
	for i := 0; i < length; i++ {
		result[i] = alphanumeric[gen.Intn(len(alphanumeric))]
	}

	return string(result)
}

func integer32With(gen iGen, length, min, max int) []int32 {
	// Create a slice to store the random integers
	randomIntegers := make([]int32, length)

	// Generate random integers within the specified range
	for i := 0; i < length; i++ {
		randomIntegers[i] = int32(gen.Intn(max-min+1) + min)
	}

	return randomIntegers
}

func roll10KWith(gen iGen, winRatio int32) bool {
	randomWeight := gen.Intn(10000)
	return (randomWeight < int(winRatio))
}

func indexWithTotalWith(gen iGen, totalWeight int, weights []int32) int {
	// A non-positive total (empty weights or an all-zero / malformed gacha CMS
	// table) has no valid index to return. Degrade to -1 instead of panicking the
	// live roll path — gen.Intn(0) would otherwise panic. Callers must treat -1 as
	// "no selectable entry".
	if totalWeight <= 0 || len(weights) == 0 {
		return -1
	}

	// Generate a random number between [0, total weight)
	randomWeight := gen.Intn(totalWeight)

	// Iterate over the weights to find the corresponding index
	runningWeight := 0
	for i, weight := range weights {
		runningWeight += int(weight)
		if randomWeight < runningWeight {
			return i
		}
	}

	// This should never happen
	panic("impossible")
}

func ShuffleWith[T any](gen iGen, slice []T) {
	n := len(slice)
	for i := n - 1; i > 0; i-- {
		j := gen.Intn(i + 1)
		slice[i], slice[j] = slice[j], slice[i]
	}
}

func ToShuffledSliceWith[T any](gen iGen, source []T) []T {
	newSlice := make([]T, len(source))
	copy(newSlice, source)
	ShuffleWith(gen, newSlice)
	return newSlice
}

func PickItemWith[T any](gen iGen, items []T) T {
	if len(items) == 0 {
		var zero T
		return zero
	}
	idx := gen.Intn(len(items))
	return items[idx]
}

func PickItemsWith[T any](gen iGen, items []T, count int) []T {
	shuffled := make([]T, len(items))
	copy(shuffled, items)

	ShuffleWith(gen, shuffled)

	if count >= len(shuffled) {
		return shuffled
	}
	return shuffled[:count]
}

func newRng() (*rand2.PCG, uint64, uint64) {
	seed1, seed2 := GenSeed()
	rng := rand2.NewPCG(seed1, seed2)
	return rng, seed1, seed2
}

func newRngWith(seed1, seed2 uint64) *rand2.PCG {
	return rand2.NewPCG(seed1, seed2)
}

func init() {
	gGen = NewLocked()
}

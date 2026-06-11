package container

type FCircularBuffer[T any] struct {
	buffer []T
	head   int
	tail   int
	size   int
	count  int
}

func NewCircularBuffer[T any](size int) *FCircularBuffer[T] {
	// size <= 0 is a programming error: a 0 size makes Enqueue/Dequeue divide by
	// this.size (panic), and a negative size panics make() itself. Fail fast at
	// construction with a clear message instead of a cryptic later panic.
	if size <= 0 {
		panic("container.NewCircularBuffer: size must be > 0")
	}
	return &FCircularBuffer[T]{
		buffer: make([]T, size),
		size:   size,
	}
}

func (this *FCircularBuffer[T]) Enqueue(element T) {
	if this.count == this.size {
		// Buffer is full, need to overwrite the oldest data
		this.head = (this.head + 1) % this.size // Move head to the next oldest element
	} else {
		// Buffer is not full
		this.count++
	}

	this.buffer[this.tail] = element
	this.tail = (this.tail + 1) % this.size // Move tail to the next position
}

func (this *FCircularBuffer[T]) Dequeue() T {
	var zero T
	if this.count == 0 {
		return zero
	}
	element := this.buffer[this.head]
	this.buffer[this.head] = zero // Avoid memory leak
	this.head = (this.head + 1) % this.size
	this.count--
	return element
}

// GetData retrieves the data from the buffer as a slice
func (this *FCircularBuffer[T]) GetData() []T {
	data := make([]T, this.count)

	if this.head+this.count <= this.size {
		// No wrapping case
		copy(data, this.buffer[this.head:this.head+this.count])
	} else {
		// Wrapping case
		copy(data, this.buffer[this.head:])
		copy(data[this.size-this.head:], this.buffer[:this.head+this.count-this.size])
	}

	return data
}

func (this *FCircularBuffer[T]) Size() int {
	return this.count
}

func (this *FCircularBuffer[T]) IsEmpty() bool {
	return this.count == 0
}

// Clear empties the circular buffer.
func (this *FCircularBuffer[T]) Clear() {
	// Reset indices and count
	this.head = 0
	this.tail = 0
	this.count = 0

	// Optionally, you can zero out the buffer if you want to ensure that all elements are cleared.
	// This step is optional and may be useful for sensitive data or to release references.
	var zero T
	for i := range this.buffer {
		this.buffer[i] = zero
	}
}

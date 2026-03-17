package appsealing

import (
	"bytes"
	"crypto/aes"
	"encoding/hex"
	"fmt"
	"io"
	"math"
	"strings"
	"time"
)

func VerifyAppSealingCredential(ORG_CREDENTIAL string, AES_IV string, AES_KEY string, credential string) error {
	var decryptedUTC int64
	decryptedBuffer := make([]byte, 8)

	encryptedUTC, _ := stringToByteArray(credential[:32])
	aesKey, _ := stringToByteArray(AES_KEY)
	aesIv, _ := stringToByteArray(AES_IV)

	result := make([]byte, 16)
	err := aesCtrTransform(aesKey, aesIv, bytes.NewReader(encryptedUTC), bytes.NewBuffer(result[:0]))
	if err != nil {
		return err
	}

	copy(decryptedBuffer, result[:8])
	decryptedUTC = int64(binaryLittleEndianToUint64(decryptedBuffer))
	// fmt.Println("** UTC =", decryptedUTC)

	currentUTC := time.Now().Unix()
	if math.Abs(float64(currentUTC-decryptedUTC)) > 10 {
		return fmt.Errorf("Invalid UTC value has sent: %d (current = %d, diff = %d)\n", decryptedUTC, currentUTC, int64(math.Abs(float64(currentUTC-decryptedUTC))))
	}

	//fmt.Printf("** UTC verified: %d (current = %d, diff = %d)\n", decryptedUTC, currentUTC, int64(math.Abs(float64(currentUTC-decryptedUTC))))

	aesKey2 := make([]byte, 16)
	copy(aesKey2[:8], decryptedBuffer[:8])
	xor, _ := stringToByteArray(ORG_CREDENTIAL[52 : 52+16])
	copy(aesKey2[8:], xor)

	ivBytes, _ := stringToByteArray(AES_IV)
	for i := 0; i < 16; i++ {
		aesKey2[i] ^= ivBytes[i]
	}

	encryptedCredential, _ := stringToByteArray(credential[32 : 32+256])
	decryptedCredential := make([]byte, len(encryptedCredential))
	err = aesCtrTransform(aesKey2, aesIv, bytes.NewReader(encryptedCredential), bytes.NewBuffer(decryptedCredential[:0]))
	if err != nil {
		return err
	}

	decryptedHex := strings.ToUpper(hex.EncodeToString(decryptedCredential))
	expectedHex := strings.ToUpper(ORG_CREDENTIAL)
	if decryptedHex != expectedHex {
		return fmt.Errorf("Invalid credential value has sent")
	}

	return nil
}

func aesCtrTransform(key []byte, salt []byte, input io.Reader, output io.Writer) error {
	block, err := aes.NewCipher(key)
	if err != nil {
		return err
	}

	blockSize := block.BlockSize()
	if len(salt) != blockSize {
		return fmt.Errorf("salt size must be same as block size (actual: %d, expected: %d)", len(salt), blockSize)
	}

	counter := make([]byte, blockSize)
	copy(counter, salt)
	xorMask := make([]byte, 0, blockSize)
	buf := make([]byte, 1)

	for {
		_, err := input.Read(buf)
		if err == io.EOF {
			break
		} else if err != nil {
			return err
		}

		if len(xorMask) == 0 {
			encryptedCounter := make([]byte, blockSize)
			block.Encrypt(encryptedCounter, counter)

			// Increment counter
			for i := blockSize - 1; i >= 0; i-- {
				counter[i]++
				if counter[i] != 0 {
					break
				}
			}
			xorMask = encryptedCounter
		}

		mask := xorMask[0]
		xorMask = xorMask[1:]
		output.Write([]byte{buf[0] ^ mask})
	}

	return nil
}

func stringToByteArray(hexStr string) ([]byte, error) {
	return hex.DecodeString(hexStr)
}

// helper: interpret 8 bytes as little-endian uint64
func binaryLittleEndianToUint64(b []byte) uint64 {
	return uint64(b[0]) | uint64(b[1])<<8 | uint64(b[2])<<16 | uint64(b[3])<<24 |
		uint64(b[4])<<32 | uint64(b[5])<<40 | uint64(b[6])<<48 | uint64(b[7])<<56
}

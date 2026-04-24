<!-- 이 파일은 한글 번역본입니다. Claude는 이 파일을 읽지 않습니다. -->

# Unity C# 코드 컨벤션

> 이 프로젝트의 모든 C# 코드는 다음 규칙을 반드시 따라야 합니다.

## 명명 규칙 (Naming)

| 요소 | 표기법 | 예시 |
|---------|--------|---------|
| 네임스페이스 (Namespace) | PascalCase | `MyGame.GameFlow` |
| 클래스 / 구조체 | PascalCase | `PlayerController` |
| 인터페이스 (Interface) | I + PascalCase | `IDamageable` |
| 메서드 (Method) | PascalCase | `GetDirection()` |
| public 필드 | PascalCase | `MaxHealth` |
| private / protected 필드 | camelCase (접두사 없음) | `currentHealth` |
| static 필드 | PascalCase | `SharedInstance` |
| 상수 (const) | PascalCase | `MaxItems` |
| 프로퍼티 (Property) | PascalCase | `IsAlive` |
| 이벤트 (Event) | PascalCase (동사구) | `DoorOpened` |
| 열거형 (Enum) 타입 | PascalCase 단수형 | `WeaponType` |
| 열거형 (Enum) 값 | PascalCase | `RocketLauncher` |
| [Flags] 열거형 타입 | PascalCase 복수형 | `AttackModes` |
| 지역 변수 | camelCase | `elapsedTime` |
| 매개변수 (Parameter) | camelCase | `damageAmount` |
| 타입 매개변수 | T + PascalCase | `TElement` |

### 명명 규칙 상세

- 변수에는 설명이 포함된 명사를 사용하세요. 루프 카운터나 수학 연산을 제외하고는 절대 축약하지 마세요.
- `bool` 변수 앞에는 동사를 붙이세요: `isDead`, `hasKey`, `canJump`.
- 메서드는 동사로 시작하세요: `GetDirection()`, `FindTarget()`. `bool`을 반환하는 메서드는 질문 형태로 작성하세요: `IsGameOver()`.
- 약어는 단어처럼 취급하세요: `XMLHTTPRequest`가 아닌 `XmlHttpRequest`로 작성합니다.
- 멤버 이름에 클래스 이름을 중복하지 마세요: `Player` 클래스 안에서는 `playerScore`가 아닌 `score`를 사용하세요.
- `private`을 포함하여 접근 제한자를 항상 명시적으로 작성하세요.
- 한 줄에 하나의 변수만 선언하세요.
- 불필요한 기본 초기화는 생략하세요 (`= 0`, `= null`, `= false`).

## 포맷팅 (Formatting)

### 들여쓰기와 공백 (Indentation and Whitespace)

- **스페이스 4칸**, 탭 사용 금지.
- 최대 줄 길이: **100자**.
- 줄 바꿈 시: 추가로 스페이스 4칸 들여쓰기.

### 중괄호: Allman 스타일 (Braces: Allman Style)

- 여는 중괄호는 **새 줄**에 작성합니다.
- 한 줄짜리 블록이라도 **절대 중괄호를 생략하지 마세요**.

```csharp
if (isAlive)
{
    TakeDamage(10f);
}
else
{
    Die();
}
```

### 간격 (Spacing)

- 인수 사이의 `,` 뒤에 띄어쓰기: `Foo(a, b, c)`
- 메서드 이름과 `(` 사이에 띄어쓰기 없음: `DoSomething()`
- `()`나 `[]` 안쪽에 띄어쓰기 없음: `array[index]`, `Method(arg)`
- `if`/`for`/`while` 뒤에 띄어쓰기: `if (condition)`
- 이항 연산자 양옆에 띄어쓰기: `x == y`, `a + b`
- 단항 연산자 뒤에 띄어쓰기 없음: `!isDead`, `++count`

### 수직 간격 (Vertical Spacing)

- 메서드 사이에는 빈 줄을 하나 둡니다.
- 클래스 사이에는 빈 줄을 두 개 둡니다.
- 관련된 메서드끼리 그룹화합니다.
- 타입 멤버 사이에는 최대 하나의 빈 줄만 둡니다.

### #region

- **`#region`을 사용하지 마세요.** 클래스에 영역(region) 분리가 필요하다면 더 작은 클래스들로 분할해야 합니다.

### Switch

- `case`는 `switch`에서 한 단계 들여쓰기합니다. 항상 `default`를 포함하세요.

```csharp
switch (state)
{
    case State.Idle:
        DoIdle();
        break;
    default:
        break;
}
```

## 클래스 구조 (Class Structure)

### 파일 규칙 (File Rules)

- 파일당 하나의 MonoBehaviour(또는 주요 클래스)만 작성합니다.
- 파일 이름은 MonoBehaviour 클래스 이름과 일치해야 합니다.
- 파일 및 디렉터리 이름: PascalCase.

### 멤버 순서 (Member Order)

```
1. 상수 (const)
2. static 필드
3. 필드
4. 프로퍼티
5. 이벤트 / 델리게이트
6. Unity 수명 주기 메서드 (Awake, OnEnable, Start, Update, FixedUpdate, LateUpdate, OnDisable, OnDestroy)
7. public 메서드
8. private 메서드
```

각 그룹 내에서는 접근 수준에 따라 순서를 지정합니다: `public` > `internal` > `protected` > `private`.

### 한정자 순서 (Modifier Order)

```
public / protected / internal / private
new
abstract / virtual / override / sealed
static
readonly
extern
unsafe
volatile
async
```

### 클래스 크기 (Class Size)

- 클래스는 작게 유지하세요. 단일 책임 원칙(Single Responsibility Principle)을 따르세요.
- 거대한 MonoBehaviour는 집중된 기능을 가진 컴포넌트로 분할하세요 (예: `PaddleInput`, `PaddleMovement`, `PaddleAudio`).
- 상속할 수 없는 `internal`/`private` 클래스는 `sealed`로 표시하세요.
- 인스턴스 상태가 없는 유틸리티 클래스에는 `static`을 사용하세요.

## 프로퍼티 (Properties)

- 한 줄짜리 읽기 전용: 식 본문(expression body) `=>`를 사용하세요.
- 그 외의 모든 경우: `{ get; set; }`을 사용하세요.
- 쓰기 권한을 제한해야 할 때는 `private set` 또는 `init`을 사용하세요.

```csharp
public int MaxHealth => maxHealth;
public int CurrentHealth { get; private set; }
public int Armor
{
    get => armor;
    set => armor = Mathf.Max(0, value);
}
```

## 메서드 (Methods)

- 매개변수를 최소화하세요. 관련된 매개변수는 구조체나 클래스로 그룹화하세요.
- 부작용(Side effects)을 피하세요: 메서드는 그 이름이 의미하는 바만 정확히 수행해야 합니다.
- boolean 플래그 매개변수보다 별도의 메서드를 분리하는 것을 선호하세요: `GetAngle(bool inRadians)` 대신 `GetAngleInDegrees()` 및 `GetAngleInRadians()`를 사용하세요.
- 확장 메서드는 `{Type}Extensions`라는 이름의 정적(static) 클래스 안에 두어야 합니다.

## 직렬화 (Serialization)

- 인스펙터(Inspector) 노출이 필요한 private 필드에는 `[SerializeField]`를 사용하세요.
- Unity 인스펙터 접근을 위해 public 필드를 허용합니다.
- 숫자 필드에는 `[Range(min, max)]`를 사용하세요.
- 관련된 데이터는 `[Serializable]` 구조체로 그룹화하세요.

```csharp
[SerializeField]
private float moveSpeed = 5f;

[SerializeField, Range(0f, 100f)]
private float maxHealth = 100f;

[Serializable]
public struct PlayerStats
{
    public int MovementSpeed;
    public int HitPoints;
}
```

## var 사용 (보수적 접근)

- 우변에서 타입이 명확할 때(`new`, 명시적 캐스팅, 리터럴)에**만** `var`를 사용하세요.
- 타입이 즉시 명확하지 않을 때는 명시적 타입을 사용하세요.
- `foreach` 루프에서는 명시적 타입을 사용하세요.
- `for` 루프 카운터 및 LINQ 쿼리 결과에는 `var`가 허용됩니다.

```csharp
// 허용: 타입이 명확함
var player = new PlayerController();
var enemies = new List<Enemy>();

// 필수: 타입이 명확하지 않음
int maxScore = ExampleClass.ResultSoFar();
PlayerController controller = GetComponent<PlayerController>();

// foreach: 명시적 타입 사용
foreach (Enemy enemy in enemies)
{
    enemy.TakeDamage(10f);
}
```

## 주석 (Comments)

- 코드는 그 자체로 설명이 되어야 합니다. 주석은 **무엇(what)**이 아니라 **왜(why)**를 설명해야 합니다.
- `//` (한 줄 주석)을 사용하세요. `/* */` 블록 주석은 피하세요.
- 코드 끝이 아닌 별도의 줄에 주석을 작성하세요.
- 대문자로 시작하고 마침표로 끝내세요. `//` 뒤에는 스페이스 한 칸을 둡니다.
- 주석 처리된 코드는 삭제하세요. 히스토리는 소스 컨트롤 시스템을 사용하세요.
- public 멤버에는 `<summary>` XML 주석을 사용하세요.
- 직렬화된 필드에는 주석 대신 `[Tooltip("...")]`을 사용하세요.
- TODO 포맷: `// TODO(작성자, YYYY-MM-DD): 설명.`

```csharp
/// <summary>
/// 데미지를 입히고 데미지 효과를 발생시킵니다.
/// </summary>
public void InflictDamage(float damage)
{
}

[Tooltip("좌우 마찰력의 크기입니다.")]
[SerializeField]
private float grip;
```

## 이벤트 (Events)

- 동사구로 이름을 지정하세요. "이전"에는 현재 분사(`OpeningDoor`), "이후"에는 과거 분사(`DoorOpened`)를 사용하세요.
- `System.Action<T>` 델리게이트를 사용하세요.
- 이벤트를 발생시키는 메서드는 `On`을 접두사로 사용하세요: `OnDoorOpened()`.
- null-safe 호출을 위해 `?.Invoke()`를 사용하세요.
- 핸들러 명명 규칙: `{Publisher}_{EventName}`.

```csharp
public event Action DoorOpened;
public event Action<int> PointsScored;

private void OnDoorOpened()
{
    DoorOpened?.Invoke();
}
```

## 네임스페이스 (Namespaces)

- `using` 지시문은 네임스페이스 **밖**, 파일의 맨 위에 둡니다.
- 정렬: `System.*`을 먼저 두고 그 다음은 알파벳순으로 정렬합니다.
- **파일 범위 네임스페이스(file-scoped namespace, `namespace X;`)를 사용하지 마세요.** Unity의 C# 컴파일러는 C# 9.0을 타겟으로 하며 이 기능을 지원하지 않습니다. 항상 중괄호가 있는 블록 범위 네임스페이스를 사용하세요.
- 폴더 구조를 반영하세요: `MyGame.AI`, `MyGame.UI`.
- 최대 2~3단계 깊이까지만 허용됩니다.

```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using MyGame.Utils;

namespace MyGame.GameFlow
{
    public class MyClass
    {
    }
}
```

## 기타 규칙 (Other Rules)

### 언어 키워드 (Language Keywords)

BCL 타입 대신 C# 키워드를 사용하세요: `String` 대신 `string`, `Int32` 대신 `int`.

### 문자열 (Strings)

- 문자열 연결을 위해 문자열 보간(`$""`)을 사용하세요.
- 루프에서 반복적인 연결을 할 때는 `StringBuilder`를 사용하세요.

### 연산자 (Operators)

- `&` 및 `|` 대신 항상 단락 평가(short-circuit) 연산자인 `&&`와 `||`를 사용하세요.

### new 연산자 (new Operator)

- 타입이 명확할 때는 `var` 또는 타겟 타입 `new()`를 사용하세요. 객체 초기화자(object initializer)를 활용하세요.

```csharp
var config = new GameConfig
{
    MaxPlayers = 4,
    RoundTime = 120f,
};
```

### 컬렉션 (Collections)

- 크기가 가변적인 컨테이너: `List<T>`를 선호하세요.
- 크기가 고정된 컨테이너: 배열(Array)을 선호하세요.
- 가능한 경우 컬렉션 표현식을 사용하세요: `string[] vowels = ["a", "e"];`

### using 문 (using Statement)

- `IDisposable` 인터페이스에 대해 (중괄호 없는) `using` 선언을 사용하세요.

### LINQ

- 쿼리 변수에 의미 있는 이름을 사용하세요.
- 다른 절보다 `where`를 먼저 작성하세요.
- 긴 메서드 체인보다 짧은 메서드 체인을 선호하세요.

### nameof

- 식별자에 문자열 리터럴 대신 `nameof()`를 사용하세요.

### struct vs class

- 기본적으로 `class`를 사용하세요. 값 타입 의미론(Vector3, Bounds 등)을 가질 때만 `struct`를 사용하세요.

## UI Toolkit 명명 규칙 (UXML/USS)

**BEM** (Block Element Modifier) 방식의 **kebab-case**를 사용하세요:

```
block-name__element-name--modifier-name
```

- Block: 독립적인 UI 컴포넌트 (`navbar-menu`)
- Element: 블록의 자식, `__`로 연결 (`navbar-menu__shop-button`)
- Modifier: 변형/상태, `--`로 연결 (`navbar-menu__shop-button--small`)
- 프레젠테이션용 이름이 아닌 의미론적(semantic) 이름을 사용하세요: `button--red`가 아닌 `button--quit`.
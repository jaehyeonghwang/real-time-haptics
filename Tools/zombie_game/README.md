# 꼬마 좀비 묘지

공중에 떠 있는 묘지에서 울타리를 지키며 좀비를 쏘는 VR 게임이다. 총은 권총과 기관총 두 가지다.

진동은 **플레이어에게 보이는 물체의 움직임에서만** 나온다. 총을 쐈다거나 좀비가 맞았다는 게임 내부 사건은 진동을 만드는 데 쓰지 않는다.

## 시작하기

1. Unity 메뉴에서 `HapticLens > Zombie Game > Open Scene`을 누르거나 [ZombieGame 씬](../../Assets/ZombieGame/ZombieGame.unity)을 연다.
2. 헤드셋을 Link로 연결하고 Play를 누른다. 헤드셋이 없으면 마우스로 할 수 있다.
3. 방아쇠를 당기면 시작한다. 방아쇠를 당긴 손이 총을 잡고 다른 손이 등불을 든다.

| 동작 | 헤드셋 | 키보드와 마우스 |
| --- | --- | --- |
| 쏘기 | 방아쇠 | 왼쪽 버튼 |
| 권총과 기관총 바꾸기 | A 또는 X | Q, 바로 고르기는 1과 2 |
| 장전 | 총을 든 손의 옆 버튼 | R |
| 진동 방식 바꾸기 | B 또는 Y | B |
| 몸 돌리기 | 스틱 좌우 | 마우스 |
| 눈높이 | 스틱 위아래 | 위아래 화살표 |
| 보고 있는 쪽을 정면으로 | 키보드 H | |
| 진동용 카메라 화면 보기 | 키보드 V | V |

탄창이 비면 저절로 장전한다. 앉아서 하든 서서 하든 시작할 때 눈높이를 1.42 m로 맞춘다. 화면에 보이는 고리가 총알이 맞는 자리다. 몸에 닿으면 빨간색, 머리에 닿으면 노란색이 된다.

## 규칙

- 여섯 라운드를 버티면 이긴다. 좀비는 무덤에서 기어 나와 울타리를 두드리고, 울타리 판이 다 부서진 자리로 들어와 플레이어를 때린다. 하트 다섯 개를 다 잃으면 진다.
- 3라운드부터 뒤쪽 무덤도 열린다. 시야 밖에서 가까워지는 좀비는 소리와 화면 가장자리의 화살표로 알려 준다.
- 권총은 한 발이 세고 총알이 끝없다. 기관총은 빠르지만 한 발이 약하고 총알이 정해져 있다. 라운드 사이에 80발을 받고, 좀비를 잡으면 가끔 10발을 더 받는다.
- 머리를 맞히면 더 아프고 점수도 두 배다. 호박을 쓴 좀비는 머리를 쏘면 호박부터 깨진다.
- 마당의 호박 등을 쏘면 부풀었다가 터지면서 둘레 2.3 m 안의 좀비를 날린다.
- 라운드가 끝나면 울타리와 호박이 돌아오고 하트를 하나 되찾는다.

## 진동 규칙

총, 좀비, 울타리 판, 호박에는 저마다 그 물체만 찍는 카메라가 있다. 64 × 64 영상의 위상 가속도(HapticLens)를 구해 같은 프레임에 진동 세기로 바꾼다. 카메라는 물체에 붙어 있어서 손을 흔들거나 고개를 돌려도 진동이 생기지 않는다.

- **보이는 것만.** 물체가 두 눈 가운데 한쪽 화면에라도 들어와 있고 벽에 가리지 않아야 진동한다. 고개를 돌려 화면에서 벗어나면 0.08초 만에 사라진다. 뒤에서 울타리를 두드리는 좀비는 들리지만 진동하지 않는다.
- **총도 같다.** 총을 화면 밖으로 내리고 쏘면 진동이 없다. 총은 언제나 진동하게 하려면 `ZHaptics`의 `gunNeedsToBeSeen`을 끈다.
- **손.** 총은 총을 든 손에만, 나머지는 두 손에 온다. 물체가 있는 쪽 손이 더 세다. 3 m보다 멀면 거리에 따라 약해진다.
- **카메라 수.** 총에 하나를 쓰고 네 개는 지금 중요한 물체가 나눠 쓴다. 보이는 것이 먼저고, 그중에서는 겨누고 있는 것, 방금 맞은 것, 때리려는 것이 먼저다.

B 버튼으로 `보이는 것만`, `안 보여도 전부`, `끔`을 바꿔 가며 비교할 수 있다. 뒤쪽 울타리를 두드리는 좀비가 있을 때 바꿔 보면 차이가 바로 느껴진다.

## 고치기

씬은 코드로 만든다. `HapticLens > Zombie Game > Build Scene`을 누르면 씬, 프리팹, 메시, 재질, 글꼴을 다시 만든다. 씬에서 손으로 고친 것은 지워지므로 오래 둘 변경은 코드에서 한다.

| 바꿀 것 | 위치 |
| --- | --- |
| 라운드별 좀비 수, 속도, 하트 | [ZGame.cs](../../Assets/ZombieGame/Scripts/ZGame.cs) |
| 총의 연사, 탄창, 반동 | [ZombieGameBuilder.Guns.cs](../../Assets/ZombieGame/Editor/ZombieGameBuilder.Guns.cs) |
| 좀비 종류와 체력, 진동 세기 기준값 | [ZombieGameBuilder.cs](../../Assets/ZombieGame/Editor/ZombieGameBuilder.cs) |
| 묘지 배치 | [ZombieGameBuilder.World.cs](../../Assets/ZombieGame/Editor/ZombieGameBuilder.World.cs) |
| 진동 규칙 | [ZHaptics.cs](../../Assets/ZombieGame/Scripts/ZHaptics.cs) |

직접 만든 소리와 그림은 스크립트로 다시 만들 수 있다. NumPy, SciPy, soundfile, Pillow가 필요하다.

```powershell
python Tools/zombie_game/make_sounds.py
python Tools/zombie_game/make_textures.py
```

## 헤드셋 없이 점검하기

프로젝트를 닫은 상태에서 실행한다. 결과는 `Library/ZombieGame`에 남는다. 마지막 단어를 바꿔 고른다.

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.5.0f1\Editor\Unity.exe" -batchmode -force-d3d11 -projectPath . -executeMethod ZombieGame.EditorTools.ZombieGameCheck.Bot
```

| 이름 | 하는 일 |
| --- | --- |
| `Bot` | 봇이 여섯 라운드를 한다. 안 보이는 물체가 진동했는지, 쏠 때마다 진동했는지 센다. `-zombieLazy`는 쏘지 않는 봇, `-zombieClumsy`는 사람처럼 서툰 봇이다. |
| `Measure` | 물체마다 움직임의 크기를 잰다. 진동 세기 기준값은 이 숫자로 정했다. |
| `Shots` | 장면 사진 25장을 찍는다. |
| `Black` | 처음에 아무것도 안 보이던 카메라가 나중에 들어온 물체를 잡는지 확인한다. |

## 쓴 에셋

모두 무료이고 출처 표시 의무가 없거나 글꼴 라이선스만 지키면 된다. 라이선스 원문은 각 폴더에 있다.

- [Kenney](https://kenney.nl): Graveyard Kit, Blaster Kit, Particle Pack, Impact Sounds, Interface Sounds, Sci-Fi Sounds, Music Jingles (CC0)
- [배민 주아체](https://fonts.google.com/specimen/Jua) (SIL Open Font License)

총은 Blaster Kit 모델을 움직이는 부품으로 나눠 고쳤고 권총의 슬라이드와 몸통은 새로 만들었다. 좀비는 Graveyard Kit의 좀비에 색을 입히고 코드로 움직인다. 총소리, 좀비 목소리, 음악은 직접 합성했다.

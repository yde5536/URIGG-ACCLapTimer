// URIGG 랩노트 LED 패널 (ESP32-C3 + WS2812B 8×8)
//
// 무엇을 그릴지는 PC의 랩노트가 정한다. 이 프로그램은 받은 그림을 켜기만 한다.
// 그래서 LED 기능이 늘어나도 랩노트만 업데이트하면 되고, 이 프로그램은 다시 넣지 않아도 된다.
//
// 배선: GPIO4 → 저항 330~470Ω → 패널 DIN,  5V → 패널 5V,  GND → 패널 GND
// 라이브러리: Adafruit NeoPixel.  Arduino IDE 보드 설정: ESP32C3 Dev Module, USB CDC On Boot = Enabled
//
// 통신 (USB 시리얼):
//   PC → '?'                          : "URIGG-LED 1\n"으로 대답한다 (어느 포트가 이 보드인지 찾는 데 쓴다)
//   PC → A5 5A, RGB 192바이트, 검사합 : 그림 한 장. 검사합 = 192바이트를 더한 값의 아래 8비트

#include <Adafruit_NeoPixel.h>

const int PIN = 4;
const int COUNT = 64;
const int BYTES = COUNT * 3;

// USB 구멍 하나로 켜므로 전류를 막는다. 모두 흰색 최대면 약 3.8A라 USB가 버티지 못한다.
const float LIMIT_MA = 350;        // LED가 쓸 수 있는 전류의 상한 (계산값)
const float MA_PER_CHANNEL = 20;   // 색 하나를 최대로 켤 때 LED 하나가 쓰는 전류
const float MA_IDLE = 1;           // 꺼진 LED 하나가 쓰는 전류

const unsigned long SILENT_MS = 2000;   // 이만큼 그림이 안 오면 끈다 (랩노트가 꺼졌을 때)

Adafruit_NeoPixel strip(COUNT, PIN, NEO_GRB + NEO_KHZ800);

uint8_t buf[BYTES];
int state = 0;          // 0: A5 기다림, 1: 5A 기다림, 2: 그림 받는 중, 3: 검사합
int got = 0;
uint8_t sum = 0;
unsigned long lastFrame = 0, lastByte = 0;
bool lit = false;

void show(const uint8_t *p) {
  uint32_t total = 0;
  for (int i = 0; i < BYTES; i++) total += p[i];
  float want = total * MA_PER_CHANNEL / 255.0f;
  float room = LIMIT_MA - COUNT * MA_IDLE;
  float k = want > room ? room / want : 1.0f;
  for (int i = 0; i < COUNT; i++)
    strip.setPixelColor(i, (uint8_t)(p[i * 3] * k), (uint8_t)(p[i * 3 + 1] * k), (uint8_t)(p[i * 3 + 2] * k));
  strip.show();
}

void off() {
  strip.clear();
  strip.show();
  lit = false;
}

void feed(uint8_t b) {
  switch (state) {
    case 0:
      if (b == 0xA5) state = 1;
      else if (b == '?') Serial.print("URIGG-LED 1\n");
      break;
    case 1:
      state = b == 0x5A ? 2 : 0;
      got = 0;
      sum = 0;
      break;
    case 2:
      buf[got++] = b;
      sum += b;
      if (got == BYTES) state = 3;
      break;
    case 3:
      state = 0;
      if (b == sum) {      // 깨진 그림은 버린다
        show(buf);
        lit = true;
        lastFrame = millis();
      }
      break;
  }
}

void setup() {
  strip.begin();
  off();
  Serial.setRxBufferSize(1024);
  Serial.begin(115200);
  // 켜졌다는 표시: 첫 LED 하나만 약하게 잠깐 (배선 확인용)
  strip.setPixelColor(0, 0, 12, 0);
  strip.show();
  delay(400);
  off();
}

void loop() {
  unsigned long now = millis();
  while (Serial.available() > 0) {
    feed((uint8_t)Serial.read());
    lastByte = now;
  }
  if (state != 0 && now - lastByte > 200) state = 0;     // 그림이 중간에 끊기면 처음부터 다시
  // now는 그림을 켜기 전에 잰 시각이라 lastFrame보다 이르다. 빼면 아주 큰 수가 되어 바로 꺼지므로 다시 잰다.
  if (lit && millis() - lastFrame > SILENT_MS) off();
  delay(1);
}

// A panel page with the weather on it asks the real Open-Meteo. When that turns a CI machine away (429), the browser logs an
// error, and a spec that allows no console errors fails for something it does not test. Such a spec calls this first.
const FORECAST = {
  current: { temperature_2m: 12, apparent_temperature: 10, relative_humidity_2m: 60, weather_code: 0, is_day: 1 },
  hourly: { time: [], temperature_2m: [], weather_code: [], precipitation_probability: [], is_day: [] },
  daily: { time: ['2026-01-01'], weather_code: [0], temperature_2m_max: [15], temperature_2m_min: [5] },
};

module.exports.fakeWeather = (page) => page.route('https://api.open-meteo.com/**', (route) => route.fulfill({ json: FORECAST }));

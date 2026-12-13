// Field length limits; the Query API enforces the same numbers (Models/InputLimits.cs).
export const LIMITS = {
  name: 100,
  comment: 5000,
  url: 2048,
  email: 254,
  secret: 1024,
  password: 256,
} as const;

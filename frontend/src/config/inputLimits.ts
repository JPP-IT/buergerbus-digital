// The server refuses longer texts (backend/Services/InputRules.cs), so the inputs stop there as well.
export const INPUT_LIMITS = {
  username: 100,
  email: 254,
  remark: 1000,
  shortText: 50,
  text: 200,
} as const

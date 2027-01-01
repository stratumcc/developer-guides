import { PrismaPg } from '@prisma/adapter-pg';
import { PrismaClient } from './generated/prisma/client';
import { config } from './connect';

// Prisma 7 with the pg adapter takes the same node-postgres options.
const adapter = new PrismaPg({ ...config, max: 20, maxLifetimeSeconds: 300 });

export const prisma = new PrismaClient({ adapter });
